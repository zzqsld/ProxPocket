package com.proxpocket.app.usb

import android.annotation.SuppressLint
import android.bluetooth.BluetoothDevice
import android.bluetooth.BluetoothGatt
import android.bluetooth.BluetoothGattCallback
import android.bluetooth.BluetoothGattCharacteristic
import android.bluetooth.BluetoothGattDescriptor
import android.bluetooth.BluetoothProfile
import android.content.Context
import android.os.Build
import java.io.IOException
import java.util.UUID
import java.util.concurrent.CountDownLatch
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

class BluetoothLeUartLink private constructor(
    private val context: Context,
    private val device: BluetoothDevice,
) : Pm3ByteLink {
    private val connected = CountDownLatch(1)
    private val inbound = LinkedBlockingQueue<ByteArray>()
    private val writeLock = Any()
    private val readLock = Any()

    @Volatile
    private var gatt: BluetoothGatt? = null

    @Volatile
    private var rx: BluetoothGattCharacteristic? = null

    @Volatile
    private var tx: BluetoothGattCharacteristic? = null

    @Volatile
    private var connectionError: String? = null

    @Volatile
    private var closed = false

    private val resourcesClosed = AtomicBoolean(false)

    @Volatile
    private var mtu = DEFAULT_MTU

    @Volatile
    private var pendingWrite: CountDownLatch? = null

    @Volatile
    private var pendingWriteStatus = BluetoothGatt.GATT_FAILURE
    private var currentPacket = ByteArray(0)
    private var currentOffset = 0

    private val callback = object : BluetoothGattCallback() {
        override fun onConnectionStateChange(gatt: BluetoothGatt, status: Int, newState: Int) {
            if (status != BluetoothGatt.GATT_SUCCESS) {
                failConnection("BLE 连接状态错误 ($status)")
                close()
                return
            }
            if (newState == BluetoothProfile.STATE_CONNECTED) {
                if (!gatt.discoverServices()) failConnection("无法发现 BLE 服务")
            } else if (newState == BluetoothProfile.STATE_DISCONNECTED) {
                if (connected.count > 0) failConnection("BLE 连接已断开")
                close()
            }
        }

        override fun onServicesDiscovered(gatt: BluetoothGatt, status: Int) {
            if (status != BluetoothGatt.GATT_SUCCESS) {
                failConnection("BLE 服务发现失败 ($status)")
                return
            }
            val service = gatt.getService(SERVICE_UUID)
            val notify = service?.getCharacteristic(NOTIFY_UUID)
            val write = service?.getCharacteristic(WRITE_UUID)
            if (notify == null || write == null) {
                failConnection("未找到 TD5322A BLE UART 服务 FF00/特征 FF01、FF02")
                return
            }
            if (notify.properties and BluetoothGattCharacteristic.PROPERTY_NOTIFY == 0) {
                failConnection("BLE FF01 特征不支持 notify")
                return
            }
            if (write.properties and (BluetoothGattCharacteristic.PROPERTY_WRITE or
                    BluetoothGattCharacteristic.PROPERTY_WRITE_NO_RESPONSE) == 0
            ) {
                failConnection("BLE FF02 特征不支持 write")
                return
            }
            val descriptor = notify.getDescriptor(CCCD_UUID)
            if (descriptor == null || !gatt.setCharacteristicNotification(notify, true)) {
                failConnection("无法启用 BLE 接收通知")
                return
            }

            rx = notify
            tx = write
            @Suppress("DEPRECATION")
            run {
                descriptor.value = BluetoothGattDescriptor.ENABLE_NOTIFICATION_VALUE
                if (!gatt.writeDescriptor(descriptor)) failConnection("无法订阅 BLE 接收通知")
            }
        }

        override fun onDescriptorWrite(gatt: BluetoothGatt, descriptor: BluetoothGattDescriptor, status: Int) {
            if (status == BluetoothGatt.GATT_SUCCESS) {
                connected.countDown()
                gatt.requestMtu(MAX_MTU)
            } else {
                failConnection("BLE 接收通知订阅失败 ($status)")
            }
        }

        override fun onMtuChanged(gatt: BluetoothGatt, mtu: Int, status: Int) {
            if (status == BluetoothGatt.GATT_SUCCESS) this@BluetoothLeUartLink.mtu = mtu
        }

        @Deprecated("Deprecated in Android 13; retained for API 26-32")
        override fun onCharacteristicChanged(gatt: BluetoothGatt, characteristic: BluetoothGattCharacteristic) {
            characteristic.value?.let { inbound.offer(it.copyOf()) }
        }

        override fun onCharacteristicChanged(
            gatt: BluetoothGatt,
            characteristic: BluetoothGattCharacteristic,
            value: ByteArray,
        ) {
            inbound.offer(value.copyOf())
        }

        override fun onCharacteristicWrite(
            gatt: BluetoothGatt,
            characteristic: BluetoothGattCharacteristic,
            status: Int,
        ) {
            pendingWriteStatus = status
            pendingWrite?.countDown()
        }
    }

    @SuppressLint("MissingPermission")
    fun open(): BluetoothLeUartLink {
        gatt = device.connectGatt(context, false, callback, BluetoothDevice.TRANSPORT_LE)
            ?: throw IOException("无法创建 BLE GATT 连接")
        val ready = try {
            connected.await(CONNECT_TIMEOUT_SECONDS, TimeUnit.SECONDS)
        } catch (ex: InterruptedException) {
            Thread.currentThread().interrupt()
            close()
            throw IOException("BLE 连接被中断", ex)
        }
        if (!ready) {
            close()
            throw IOException("BLE 连接超时")
        }
        connectionError?.let {
            close()
            throw IOException(it)
        }
        return this
    }

    override fun read(buffer: ByteArray, timeoutMs: Int): Int {
        synchronized(readLock) {
            if (closed) return -1
            if (currentOffset < currentPacket.size) return copyCurrentPacket(buffer)
            val next = try {
                inbound.poll(timeoutMs.toLong().coerceAtLeast(1), TimeUnit.MILLISECONDS)
            } catch (ex: InterruptedException) {
                Thread.currentThread().interrupt()
                return -1
            } ?: return if (closed) -1 else 0
            if (next.isEmpty() || closed) return -1
            currentPacket = next
            currentOffset = 0
            return copyCurrentPacket(buffer)
        }
    }

    override fun write(buffer: ByteArray, length: Int, timeoutMs: Int): Int {
        val gattConnection = gatt ?: return -1
        val characteristic = tx ?: return -1
        if (closed) return -1
        val supportsResponse = characteristic.properties and BluetoothGattCharacteristic.PROPERTY_WRITE != 0
        val writeType = if (supportsResponse) {
            BluetoothGattCharacteristic.WRITE_TYPE_DEFAULT
        } else {
            BluetoothGattCharacteristic.WRITE_TYPE_NO_RESPONSE
        }
        val maxPayload = (mtu - 3).coerceAtLeast(20)

        synchronized(writeLock) {
            var offset = 0
            while (offset < length) {
                if (closed) return if (offset > 0) offset else -1
                val count = minOf(maxPayload, length - offset)
                val chunk = buffer.copyOfRange(offset, offset + count)
                val completion = CountDownLatch(1)
                pendingWrite = completion
                pendingWriteStatus = BluetoothGatt.GATT_FAILURE

                @Suppress("DEPRECATION")
                val queued = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                    gattConnection.writeCharacteristic(characteristic, chunk, writeType) == BluetoothGatt.GATT_SUCCESS
                } else {
                    characteristic.writeType = writeType
                    characteristic.value = chunk
                    gattConnection.writeCharacteristic(characteristic)
                }
                if (!queued) {
                    pendingWrite = null
                    throw IOException("BLE 写入未能排队")
                }
                if (!completion.await(timeoutMs.toLong().coerceAtLeast(1), TimeUnit.MILLISECONDS)) {
                    pendingWrite = null
                    throw IOException("BLE 写入超时")
                }
                if (pendingWriteStatus != BluetoothGatt.GATT_SUCCESS) {
                    pendingWrite = null
                    throw IOException("BLE 写入失败 ($pendingWriteStatus)")
                }
                pendingWrite = null
                offset += count
            }
        }
        return length
    }

    override fun close() {
        closed = true
        inbound.offer(ByteArray(0))
        pendingWriteStatus = BluetoothGatt.GATT_FAILURE
        pendingWrite?.countDown()
        if (!resourcesClosed.compareAndSet(false, true)) return
        val connection = gatt
        gatt = null
        if (connection != null) {
            runCatching { connection.disconnect() }
            runCatching { connection.close() }
        }
    }

    private fun copyCurrentPacket(buffer: ByteArray): Int {
        val count = minOf(buffer.size, currentPacket.size - currentOffset)
        currentPacket.copyInto(buffer, 0, currentOffset, currentOffset + count)
        currentOffset += count
        if (currentOffset == currentPacket.size) {
            currentPacket = ByteArray(0)
            currentOffset = 0
        }
        return count
    }

    private fun failConnection(message: String) {
        connectionError = message
        connected.countDown()
    }

    companion object {
        private const val DEFAULT_MTU = 23
        private const val MAX_MTU = 247
        private const val CONNECT_TIMEOUT_SECONDS = 25L
        private val SERVICE_UUID: UUID = UUID.fromString("0000ff00-0000-1000-8000-00805f9b34fb")
        private val NOTIFY_UUID: UUID = UUID.fromString("0000ff01-0000-1000-8000-00805f9b34fb")
        private val WRITE_UUID: UUID = UUID.fromString("0000ff02-0000-1000-8000-00805f9b34fb")
        private val CCCD_UUID: UUID = UUID.fromString("00002902-0000-1000-8000-00805f9b34fb")

        fun connect(context: Context, device: BluetoothDevice): BluetoothLeUartLink =
            BluetoothLeUartLink(context.applicationContext, device).open()
    }
}

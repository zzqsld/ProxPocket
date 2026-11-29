package com.proxpocket.app.usb

import android.bluetooth.BluetoothDevice
import android.bluetooth.BluetoothSocket
import java.io.IOException
import java.util.UUID

class BluetoothSppLink private constructor(
    private val socket: BluetoothSocket,
) : Pm3ByteLink {
    private val input = socket.inputStream
    private val output = socket.outputStream

    override fun read(buffer: ByteArray, timeoutMs: Int): Int {
        if (!socket.isConnected) return -1
        return input.read(buffer)
    }

    override fun write(buffer: ByteArray, length: Int, timeoutMs: Int): Int {
        if (!socket.isConnected) return -1
        output.write(buffer, 0, length)
        output.flush()
        return length
    }

    override fun close() {
        socket.close()
    }

    companion object {
        private val SPP_UUID: UUID = UUID.fromString("00001101-0000-1000-8000-00805F9B34FB")

        fun connect(device: BluetoothDevice): BluetoothSppLink {
            val socket = device.createRfcommSocketToServiceRecord(SPP_UUID)
            try {
                socket.connect()
                return BluetoothSppLink(socket)
            } catch (ex: IOException) {
                runCatching { socket.close() }
                throw IOException("SPP 连接失败；请先在系统蓝牙设置中配对模块并确认其启用了 SPP。", ex)
            }
        }
    }
}

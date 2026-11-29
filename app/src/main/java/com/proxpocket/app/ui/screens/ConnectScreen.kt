package com.proxpocket.app.ui.screens

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowForward
import androidx.compose.material.icons.filled.Bluetooth
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Usb
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import com.proxpocket.app.Pm3ViewModel

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ConnectScreen(vm: Pm3ViewModel, onBrowse: () -> Unit = {}) {
    val usbDevices by vm.devices.collectAsState()
    val sppDevices by vm.sppDevices.collectAsState()
    val bleDevices by vm.bleDevices.collectAsState()
    val bluetoothMessage by vm.bluetoothMessage.collectAsState()
    val connState by vm.connState.collectAsState()
    val context = LocalContext.current
    val requiredPermissions = remember { bluetoothRuntimePermissions() }
    var permissionsGranted by remember { mutableStateOf(hasBluetoothPermissions(context)) }
    val permissionLauncher = rememberLauncherForActivityResult(
        ActivityResultContracts.RequestMultiplePermissions(),
    ) {
        permissionsGranted = hasBluetoothPermissions(context)
        if (permissionsGranted) vm.refreshBluetoothDevices()
    }

    LaunchedEffect(permissionsGranted) {
        if (permissionsGranted) vm.refreshBluetoothDevices()
    }

    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text("ProxPocket") },
                actions = {
                    IconButton(onClick = {
                        vm.refreshDevices()
                        if (permissionsGranted) vm.refreshBluetoothDevices()
                    }) {
                        Icon(Icons.Filled.Refresh, contentDescription = "刷新")
                    }
                },
            )
        },
    ) { padding ->
        LazyColumn(
            modifier = Modifier
                .fillMaxSize()
                .padding(padding)
                .padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            item {
                Card(
                    modifier = Modifier.fillMaxWidth(),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.primary),
                ) {
                    Column(Modifier.padding(20.dp)) {
                        Text(
                            "ProxPocket",
                            style = MaterialTheme.typography.headlineMedium,
                            color = MaterialTheme.colorScheme.onPrimary,
                            fontWeight = FontWeight.Bold,
                        )
                        Spacer(Modifier.height(4.dp))
                        Text(
                            "RFID 安全研究工具 · 支持 PM3 Max / RDV4 / Easy",
                            style = MaterialTheme.typography.bodyMedium,
                            color = MaterialTheme.colorScheme.onPrimary.copy(alpha = 0.85f),
                        )
                    }
                }
            }

            item {
                SectionTitle("USB OTG", connState is Pm3ViewModel.ConnState.Connecting)
            }
            if (usbDevices.isEmpty()) {
                item {
                    Text(
                        "未发现 USB 设备；连接 OTG 线后刷新设备列表。",
                        color = MaterialTheme.colorScheme.outline,
                    )
                }
            } else {
                items(usbDevices, key = { "usb:${it.deviceName}" }) { item ->
                    DeviceRow(
                        item = item,
                        connecting = connState is Pm3ViewModel.ConnState.Connecting,
                        onConnect = { vm.connect(item) },
                    )
                }
            }

            item {
                Text("蓝牙连接", style = MaterialTheme.typography.titleMedium)
                Text(
                    "TD5322A BLE 使用 FF00 服务、FF01 接收通知和 FF02 发送数据。",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.outline,
                )
                Text(
                    "SPP 设备需先配对；BLE 设备可直接扫描连接。",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.outline,
                )
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    if (!permissionsGranted) {
                        Button(onClick = { permissionLauncher.launch(requiredPermissions) }) {
                            Text("授予蓝牙权限")
                        }
                    } else {
                        Button(onClick = { vm.refreshBluetoothDevices() }) {
                            Text("刷新已配对 SPP")
                        }
                        Button(onClick = { vm.scanBluetoothLe() }) {
                            Text("扫描 BLE")
                        }
                    }
                }
                TextButton(onClick = {
                    context.startActivity(Intent(Settings.ACTION_BLUETOOTH_SETTINGS))
                }) {
                    Text("系统蓝牙设置")
                }
                Text(bluetoothMessage, style = MaterialTheme.typography.bodySmall)
            }

            if (sppDevices.isEmpty()) {
                item {
                    Text(
                        "没有已配对的 SPP 设备；仅支持经典蓝牙 SPP 的模块会出现在此处。",
                        color = MaterialTheme.colorScheme.outline,
                    )
                }
            } else {
                items(sppDevices, key = { "spp:${it.address}" }) { item ->
                    BluetoothDeviceRow(
                        item = item,
                        connecting = connState is Pm3ViewModel.ConnState.Connecting,
                        onConnect = { vm.connectBluetooth(item) },
                    )
                }
            }
            if (bleDevices.isNotEmpty()) {
                item { Text("附近 BLE 设备", style = MaterialTheme.typography.titleSmall) }
                items(bleDevices, key = { "ble:${it.address}" }) { item ->
                    BluetoothDeviceRow(
                        item = item,
                        connecting = connState is Pm3ViewModel.ConnState.Connecting,
                        onConnect = { vm.connectBluetooth(item) },
                    )
                }
            }

            if (connState is Pm3ViewModel.ConnState.Error) {
                item {
                    Surface(
                        color = MaterialTheme.colorScheme.errorContainer,
                        shape = MaterialTheme.shapes.medium,
                    ) {
                        Text(
                            (connState as Pm3ViewModel.ConnState.Error).message,
                            modifier = Modifier.padding(12.dp),
                            color = MaterialTheme.colorScheme.onErrorContainer,
                        )
                    }
                }
            }

            item {
                TextButton(
                    onClick = onBrowse,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text("先逛逛功能界面（不连接设备）")
                }
            }
        }
    }
}

@Composable
private fun DeviceRow(
    item: Pm3ViewModel.UsbDeviceItem,
    connecting: Boolean,
    onConnect: () -> Unit,
) {
    Card(
        modifier = Modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface),
        elevation = CardDefaults.cardElevation(1.dp),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp, vertical = 12.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Icon(
                Icons.Filled.Usb,
                contentDescription = null,
                tint = MaterialTheme.colorScheme.primary,
                modifier = Modifier.size(32.dp),
            )
            Spacer(Modifier.size(12.dp))
            Column(Modifier.weight(1f)) {
                Text(item.name, style = MaterialTheme.typography.titleSmall)
                Text(
                    item.deviceName,
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.outline,
                )
            }
            Button(onClick = onConnect, enabled = !connecting) {
                Text("连接")
                Icon(
                    Icons.AutoMirrored.Filled.ArrowForward,
                    contentDescription = null,
                    modifier = Modifier.size(16.dp),
                )
            }
        }

    }
}

@Composable
private fun BluetoothDeviceRow(
    item: Pm3ViewModel.BluetoothDeviceItem,
    connecting: Boolean,
    onConnect: () -> Unit,
) {
    Card(
        modifier = Modifier.fillMaxWidth(),
        elevation = CardDefaults.cardElevation(1.dp),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp, vertical = 12.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Icon(
                Icons.Filled.Bluetooth,
                contentDescription = null,
                tint = MaterialTheme.colorScheme.primary,
                modifier = Modifier.size(32.dp),
            )
            Spacer(Modifier.size(12.dp))
            Column(Modifier.weight(1f)) {
                Text(item.name, style = MaterialTheme.typography.titleSmall)
                Text(
                    "${item.mode} · ${item.address}",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.outline,
                )
            }
            Button(onClick = onConnect, enabled = !connecting) {
                Text("连接")
            }
        }
    }
}

@Composable
private fun SectionTitle(title: String, connecting: Boolean) {
    Row(verticalAlignment = Alignment.CenterVertically) {
        Text(title, style = MaterialTheme.typography.titleMedium)
        Spacer(Modifier.weight(1f))
        if (connecting) CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
    }
}

private fun bluetoothRuntimePermissions(): Array<String> =
    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
        arrayOf(Manifest.permission.BLUETOOTH_SCAN, Manifest.permission.BLUETOOTH_CONNECT)
    } else {
        arrayOf(Manifest.permission.ACCESS_FINE_LOCATION)
    }

private fun hasBluetoothPermissions(context: android.content.Context): Boolean =
    bluetoothRuntimePermissions().all { permission ->
        ContextCompat.checkSelfPermission(context, permission) == PackageManager.PERMISSION_GRANTED
    }

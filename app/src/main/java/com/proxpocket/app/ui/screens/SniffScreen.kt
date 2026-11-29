package com.proxpocket.app.ui.screens

import android.text.format.Formatter
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Tab
import androidx.compose.material3.TabRow
import androidx.compose.material3.Text
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import com.proxpocket.app.Pm3ViewModel
import com.proxpocket.app.ui.TerminalView
import com.proxpocket.app.ui.ToolButton
import kotlinx.coroutines.launch
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/**
 * 嗅探管理：设备侧抓包（按设备按钮停止），读取/保存/载入 trace。
 * 带电池时可断开蓝牙去现场嗅探，回来后重新连接再读取结果。
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun SniffScreen(
    vm: Pm3ViewModel,
    onBack: () -> Unit,
    onViewTrace: () -> Unit = {},
) {
    var tab by remember { mutableIntStateOf(0) }
    val busy by vm.busy.collectAsState()
    val log by vm.log.collectAsState()
    val sniffTarget by vm.sniffTarget.collectAsState()
    val traceFiles by vm.traceFiles.collectAsState()
    val connState by vm.connState.collectAsState()
    val connected = connState is Pm3ViewModel.ConnState.Connected
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val cardInfo by vm.cardInfo.collectAsState()
    var showAttackDialog by remember { mutableStateOf(false) }

    LaunchedEffect(Unit) { vm.refreshTraceFiles() }

    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text("嗅探抓包") },
                navigationIcon = {
                    IconButton(onClick = onBack) {
                        Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "返回")
                    }
                },
            )
        },
    ) { padding ->
        Column(
            Modifier
                .fillMaxSize()
                .padding(padding)
                .padding(16.dp),
        ) {
            if (sniffTarget != null) {
                Card(
                    Modifier.fillMaxWidth(),
                    colors = CardDefaults.cardColors(
                        containerColor = MaterialTheme.colorScheme.primaryContainer,
                    ),
                ) {
                    Text(
                        "正在嗅探：$sniffTarget\n按设备上的按钮停止；现在可以断开蓝牙去现场，设备保持通电即可，回来后重新连接并读取结果。",
                        style = MaterialTheme.typography.bodySmall,
                        modifier = Modifier.padding(12.dp),
                    )
                }
                Spacer(Modifier.height(12.dp))
            }
            TabRow(selectedTabIndex = tab) {
                Tab(selected = tab == 0, onClick = { tab = 0 }, text = { Text("工具") })
                Tab(selected = tab == 1, onClick = { tab = 1 }, text = { Text("终端") })
            }
            Spacer(Modifier.height(8.dp))
            when (tab) {
                0 -> LazyVerticalGrid(
                    columns = GridCells.Fixed(4),
                    contentPadding = PaddingValues(2.dp),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    item(span = { GridItemSpan(4) }) {
                        Text(
                            "嗅探 = 偷听读卡器和卡片之间的通信。流程：① 点开始嗅探 ② 把设备贴到读卡器和卡片之间（也可以用手机 NFC 当读卡器）③ 按设备上的按钮停止 ④ 点下方读取结果。\n" +
                                "开始后手机可以断开蓝牙去现场，设备保持通电数据就不丢（存在 RAM，断电即失），回来重新连接再读取。",
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.outline,
                            modifier = Modifier.padding(bottom = 2.dp),
                        )
                    }
                    item(span = { GridItemSpan(4) }) { SniffSectionTitle("① 开始嗅探（设备独立抓包，按设备按钮停止）") }
                    item(span = { GridItemSpan(2) }) {
                        ToolButton("嗅探 M1/CPU 卡（14A）", enabled = !busy) {
                            vm.startSniff("hf 14a sniff", "ISO14443-A（M1/CPU 卡）")
                        }
                    }
                    item(span = { GridItemSpan(2) }) {
                        ToolButton("嗅探高频通用（自动识别）", enabled = !busy) {
                            vm.startSniff("hf sniff", "HF 通用")
                        }
                    }
                    item(span = { GridItemSpan(2) }) {
                        ToolButton("嗅探 iCLASS 卡", enabled = !busy) {
                            vm.startSniff("hf iclass sniff", "iCLASS")
                        }
                    }
                    item(span = { GridItemSpan(2) }) {
                        ToolButton("嗅探低频 ID 卡（LF）", enabled = !busy) {
                            vm.startSniff("lf sniff", "LF 低频")
                        }
                    }
                    item(span = { GridItemSpan(4) }) { SniffSectionTitle("② 读取结果（停止嗅探后点这里，显示在终端页）") }
                    item(span = { GridItemSpan(2) }) {
                        ToolButton("查看 14A 通信记录", enabled = !busy) {
                            scope.launch { if (vm.viewTrace("hf 14a list", "ISO14443-A 通信记录")) onViewTrace() }
                        }
                    }
                    item(span = { GridItemSpan(2) }) {
                        ToolButton("查看 M1 加密通信", enabled = !busy) {
                            scope.launch { if (vm.viewTrace("hf mf list", "M1 加密通信记录")) onViewTrace() }
                        }
                    }
                    item(span = { GridItemSpan(2) }) {
                        ToolButton("查看 15693 记录", enabled = !busy) {
                            scope.launch { if (vm.viewTrace("hf 15 list", "ISO15693 通信记录")) onViewTrace() }
                        }
                    }
                    item(span = { GridItemSpan(2) }) {
                        ToolButton("查看 iCLASS 记录", enabled = !busy) {
                            scope.launch { if (vm.viewTrace("hf iclass list", "iCLASS 通信记录")) onViewTrace() }
                        }
                    }
                    item(span = { GridItemSpan(4) }) { SniffSectionTitle("进阶：套取读卡器密钥") }
                    item(span = { GridItemSpan(4) }) {
                        ToolButton("读卡器攻击（伪装卡片，算出真读卡器的密钥）", enabled = !busy) {
                            showAttackDialog = true
                        }
                    }
                    item(span = { GridItemSpan(4) }) {
                        Text(
                            "比嗅探更直接：设备伪装成卡，真读卡器来刷时自动反推出它用的扇区密钥（mfkey32）。",
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.outline,
                        )
                    }
                    item(span = { GridItemSpan(4) }) { SniffSectionTitle("③ trace 文件（把抓到的数据存到手机）") }
                    item(span = { GridItemSpan(2) }) {
                        ToolButton("保存当前 trace 到手机", enabled = !busy && connected) { vm.saveTrace() }
                    }
                    item(span = { GridItemSpan(2) }) {
                        ToolButton("刷新文件列表", enabled = !busy) { vm.refreshTraceFiles() }
                    }
                    if (traceFiles.isEmpty()) {
                        item(span = { GridItemSpan(4) }) {
                            Text(
                                "还没有 trace 文件。停止嗅探后先点「保存当前 trace 到手机」，文件会出现在这里；点「载入」可把文件送回设备再查看。",
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.outline,
                            )
                        }
                    } else {
                        items(traceFiles, key = { it.name }, span = { GridItemSpan(4) }) { f ->
                            Card(
                                Modifier.fillMaxWidth(),
                                colors = CardDefaults.cardColors(
                                    containerColor = MaterialTheme.colorScheme.surface,
                                ),
                                elevation = CardDefaults.cardElevation(1.dp),
                            ) {
                                Column(Modifier.padding(10.dp)) {
                                    Text(f.name, style = MaterialTheme.typography.labelMedium)
                                    Text(
                                        "${Formatter.formatShortFileSize(context, f.length())} · " +
                                            SimpleDateFormat("MM-dd HH:mm", Locale.getDefault())
                                                .format(Date(f.lastModified())),
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.outline,
                                    )
                                    Row(
                                        Modifier.fillMaxWidth(),
                                        horizontalArrangement = Arrangement.End,
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        TextButton(
                                            onClick = { vm.loadTrace(f) },
                                            enabled = !busy && connected,
                                        ) { Text("载入") }
                                        TextButton(
                                            onClick = { vm.deleteTrace(f) },
                                            enabled = !busy,
                                        ) { Text("删除") }
                                    }
                                }
                            }
                        }
                        item(span = { GridItemSpan(4) }) {
                            Text(
                                "「载入」把文件写回设备，再点上面「查看 14A 通信记录」等按钮查看；M1 卡的加密通信用「查看 M1 加密通信」解。",
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.outline,
                            )
                        }
                    }
                }
                else -> TerminalView(
                    log = log,
                    busy = busy,
                    onSend = { vm.exec(it) },
                    onClear = vm::clearLog,
                    modifier = Modifier.weight(1f),
                )
            }
        }
    }

    if (showAttackDialog) {
        var uid by remember { mutableStateOf(cardInfo["UID"] ?: "") }
        AlertDialog(
            onDismissRequest = { showAttackDialog = false },
            title = { Text("读卡器攻击") },
            text = {
                Column {
                    Text(
                        "设备将伪装成这张 UID 的 M1 卡。把它贴到真读卡器上，读卡器尝试认证时会暴露密钥；按设备按钮结束后自动算出密钥。",
                        style = MaterialTheme.typography.bodySmall,
                    )
                    Spacer(Modifier.height(8.dp))
                    OutlinedTextField(
                        value = uid,
                        onValueChange = { uid = it.filter { c -> c.isDigit() || c.lowercaseChar() in 'a'..'f' }.take(8) },
                        label = { Text("伪装卡号 UID（8 位十六进制）") },
                        singleLine = true,
                    )
                }
            },
            confirmButton = {
                TextButton(
                    onClick = {
                        showAttackDialog = false
                        vm.readerAttack(uid.uppercase())
                    },
                    enabled = uid.length == 8,
                ) { Text("开始") }
            },
            dismissButton = {
                TextButton(onClick = { showAttackDialog = false }) { Text("取消") }
            },
        )
    }
}

@Composable
private fun SniffSectionTitle(text: String) {
    Text(
        text,
        style = MaterialTheme.typography.titleSmall,
        color = MaterialTheme.colorScheme.primary,
        modifier = Modifier.padding(top = 8.dp, bottom = 2.dp),
    )
}

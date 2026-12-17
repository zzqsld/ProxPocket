@file:OptIn(androidx.compose.foundation.ExperimentalFoundationApi::class)

package com.proxpocket.app.ui.screens

import android.content.Context
import android.content.Intent
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.CompareArrows
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Analytics
import androidx.compose.material.icons.filled.FolderOpen
import androidx.compose.material.icons.filled.FormatSize
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.filled.Nfc
import androidx.compose.material.icons.filled.Save
import androidx.compose.material.icons.filled.Share
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Checkbox
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.FileProvider
import com.proxpocket.app.Pm3ViewModel
import com.proxpocket.app.pm3.AccessBits
import com.proxpocket.app.pm3.DumpFile
import com.proxpocket.app.pm3.MfcDump
import kotlinx.coroutines.launch
import java.io.IOException

// ── 数据区固定浅色“纸面”配色（参考 ic.zs 数据编辑器，深色主题下也保持可读） ──
private val PaperBg = Color(0xFFFFFFFF)
private val ByteNormal = Color(0xFF212121)
private val ByteZero = Color(0xFFBDBDBD)
private val ByteUid = Color(0xFFAB47BC)     // 块 0 卡号：紫
private val ByteBcc = Color(0xFF1E88E5)     // 块 0 BCC：蓝
private val ByteKey = Color(0xFF43A047)     // 尾块 KeyA/KeyB：绿
private val ByteAccess = Color(0xFFE53935)  // 尾块控制位：红
private val ByteEdited = Color(0xFFD32F2F)  // 相对原文件被修改：红加粗
private val ByteDiff = Color(0xFFFB8C00)    // 对比模式有差异：橙加粗
private val SectorLabel = Color(0xFF757575)
private val MenuBg = Color(0xFF2D2D2D)

/**
 * M1 数据编辑器（ic.zs 风格）：整卡扇区连续滚动，字节级点按编辑。
 * 颜色含义：紫=卡号 蓝=BCC 绿=密钥 红=控制位 灰=零字节 红加粗=已修改 橙加粗=对比差异。
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun DumpViewScreen(
    vm: Pm3ViewModel,
    dump: DumpFile,
    onBack: () -> Unit,
) {
    val context = LocalContext.current
    val prefs = remember { context.getSharedPreferences("dump_editor", Context.MODE_PRIVATE) }
    val fileKey = dump.file.absolutePath
    val parsedBlocks = remember(fileKey, dump.file.lastModified()) { MfcDump.parse(dump.file) }
    val initialBlocks = parsedBlocks?.let(::copyBlocks).orEmpty()
    var currentDump by remember(fileKey) { mutableStateOf(dump) }
    var blocks by remember(fileKey) { mutableStateOf(initialBlocks) }
    var originalBlocks by remember(fileKey) { mutableStateOf(copyBlocks(initialBlocks)) }
    var fontSp by remember { mutableIntStateOf(prefs.getInt("font_sp", 12)) }
    var compareName by remember(fileKey) { mutableStateOf<String?>(null) }
    var compareBlocks by remember(fileKey) { mutableStateOf<List<MfcDump.Block>?>(null) }
    var editingCell by remember { mutableStateOf<Pair<Int, Int>?>(null) } // 块号 to 字节下标
    var inspectingTrailer by remember { mutableStateOf<MfcDump.Block?>(null) }
    var menuExpanded by remember { mutableStateOf(false) }
    var showNewDialog by remember { mutableStateOf(false) }
    var showOpenDialog by remember { mutableStateOf(false) }
    var showSaveDialog by remember { mutableStateOf(false) }
    var showAnalysis by remember { mutableStateOf(false) }
    var showEncryptDialog by remember { mutableStateOf(false) }
    var showComparePicker by remember { mutableStateOf(false) }
    var showFontDialog by remember { mutableStateOf(false) }
    var showShareSaveFirst by remember { mutableStateOf(false) }
    var showWriteSaveFirst by remember { mutableStateOf(false) }
    var showWriteConfirm by remember { mutableStateOf(false) }
    var writeUseKeyAuth by remember { mutableStateOf(false) }
    var pendingWriteBccFix by remember { mutableStateOf<String?>(null) }
    var showOverwriteConfirmation by remember { mutableStateOf(false) }
    var saving by remember { mutableStateOf(false) }
    var saveError by remember { mutableStateOf<String?>(null) }
    val clipboard = LocalClipboardManager.current
    val scope = rememberCoroutineScope()
    val dumpFiles by vm.dumpFiles.collectAsState()
    val connState by vm.connState.collectAsState()
    val cardInfo by vm.cardInfo.collectAsState()
    val hasChanges = blocks.size != originalBlocks.size ||
        blocks.indices.any { blocks[it].hex() != originalBlocks.getOrNull(it)?.hex() }

    fun save(overwrite: Boolean, onDone: (() -> Unit)? = null) {
        scope.launch {
            saving = true
            saveError = null
            try {
                val destination = vm.saveDumpEdits(currentDump, blocks, overwrite)
                currentDump = currentDump.copy(file = destination)
                originalBlocks = copyBlocks(blocks)
                showOverwriteConfirmation = false
                onDone?.invoke()
            } catch (error: IOException) {
                saveError = error.message ?: "文件写入失败"
            } catch (error: IllegalArgumentException) {
                saveError = error.message ?: "dump 数据格式无效"
            } finally {
                saving = false
            }
        }
    }

    fun applyByteEdit(blockNumber: Int, byteIndex: Int, value: Int) {
        blocks = blocks.map { b ->
            if (b.blockNumber == blockNumber) {
                val data = b.data.copyOf()
                data[byteIndex] = value.toByte()
                MfcDump.Block(b.sector, b.index, data)
            } else {
                b
            }
        }
        saveError = null
    }

    fun applyEncryptAll(keyA: String, keyB: String, onlyDefault: Boolean) {
        val ka = keyA.chunked(2).map { it.toInt(16).toByte() }.toByteArray()
        val kb = keyB.chunked(2).map { it.toInt(16).toByte() }.toByteArray()
        var changed = 0
        blocks = blocks.map { b ->
            if (!b.isTrailer) return@map b
            if (onlyDefault && b.keyA() != "FFFFFFFFFFFF") return@map b
            val data = b.data.copyOf()
            ka.copyInto(data, 0)
            kb.copyInto(data, 10)
            changed++
            MfcDump.Block(b.sector, b.index, data)
        }
        vm.postNotice("已修改 $changed 个扇区的密钥，保存后生效")
    }

    fun shareCurrentDump() {
        runCatching {
            val uri = FileProvider.getUriForFile(
                context,
                context.packageName + ".fileprovider",
                currentDump.file,
            )
            val send = Intent(Intent.ACTION_SEND).apply {
                type = "application/octet-stream"
                putExtra(Intent.EXTRA_STREAM, uri)
                putExtra(Intent.EXTRA_SUBJECT, currentDump.name)
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            }
            context.startActivity(Intent.createChooser(send, "分享数据"))
        }.onFailure { vm.postNotice("分享失败：${it.message}") }
    }

    fun startWriteFlow() {
        when {
            connState !is Pm3ViewModel.ConnState.Connected ->
                vm.postNotice("数据写卡需要先连接 Proxmark3 设备")
            hasChanges -> showWriteSaveFirst = true
            else -> showWriteConfirm = true
        }
    }

    if (showOpenDialog || showComparePicker) {
        LaunchedEffect(showOpenDialog, showComparePicker) { vm.refreshDumpFiles() }
    }

    // ── 对话框 ──────────────────────────────────────────────

    editingCell?.let { (blockNumber, startByte) ->
        blocks.firstOrNull { it.blockNumber == blockNumber }?.let { block ->
            ByteEditDialog(
                block = block,
                startByte = startByte,
                onApply = { index, value -> applyByteEdit(blockNumber, index, value) },
                onInspectAccessBits = {
                    editingCell = null
                    inspectingTrailer = block
                },
                onDismiss = { editingCell = null },
            )
        }
    }

    inspectingTrailer?.let { block ->
        AccessBitsDialog(
            block = block,
            onDismiss = { inspectingTrailer = null },
            onCopy = { clipboard.setText(AnnotatedString(block.hex())) },
        )
    }

    if (showNewDialog) {
        NewDataDialog(
            onDismiss = { showNewDialog = false },
            onConfirm = { fourK ->
                showNewDialog = false
                vm.createBlankDump(fourK)
            },
        )
    }

    if (showOpenDialog) {
        OpenDataDialog(
            dumps = dumpFiles.filter {
                it.kind == DumpFile.Kind.MFC_DUMP &&
                    it.file.absolutePath != currentDump.file.absolutePath
            },
            onDismiss = { showOpenDialog = false },
            onSelect = {
                showOpenDialog = false
                vm.selectDump(it)
            },
        )
    }

    if (showSaveDialog) {
        AlertDialog(
            onDismissRequest = { showSaveDialog = false },
            title = { Text("保存数据") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text(currentDump.name, style = MaterialTheme.typography.bodySmall)
                    Text(
                        if (hasChanges) "有未保存的修改" else "没有待保存的修改",
                        color = if (hasChanges) MaterialTheme.colorScheme.error
                        else MaterialTheme.colorScheme.outline,
                        style = MaterialTheme.typography.bodySmall,
                    )
                    Text(
                        "另存副本会保留原文件；覆盖会直接替换原文件，不可撤销。",
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.outline,
                    )
                }
            },
            confirmButton = {
                TextButton(
                    enabled = hasChanges && !saving,
                    onClick = {
                        showSaveDialog = false
                        save(overwrite = false)
                    },
                ) { Text("另存为副本") }
            },
            dismissButton = {
                Row {
                    TextButton(
                        enabled = hasChanges && !saving,
                        onClick = {
                            showSaveDialog = false
                            showOverwriteConfirmation = true
                        },
                    ) { Text("覆盖原文件", color = MaterialTheme.colorScheme.error) }
                    TextButton(onClick = { showSaveDialog = false }) { Text("取消") }
                }
            },
        )
    }

    if (showAnalysis) {
        AnalysisDialog(
            fileName = currentDump.name,
            blocks = blocks,
            onDismiss = { showAnalysis = false },
        )
    }

    if (showEncryptDialog) {
        EncryptKeysDialog(
            onDismiss = { showEncryptDialog = false },
            onConfirm = { keyA, keyB, onlyDefault ->
                showEncryptDialog = false
                applyEncryptAll(keyA, keyB, onlyDefault)
            },
        )
    }

    if (showComparePicker) {
        OpenDataDialog(
            title = "选择要对比的数据",
            dumps = dumpFiles.filter {
                it.kind == DumpFile.Kind.MFC_DUMP &&
                    it.file.absolutePath != currentDump.file.absolutePath
            },
            onDismiss = { showComparePicker = false },
            onSelect = { other ->
                showComparePicker = false
                val parsed = MfcDump.parse(other.file)
                if (parsed == null || parsed.size != blocks.size) {
                    vm.postNotice(
                        "只能与同为 ${if (blocks.size == 64) "1K" else "4K"} 的 M1 数据对比"
                    )
                } else {
                    compareName = other.name
                    compareBlocks = parsed
                }
            },
        )
    }

    if (showFontDialog) {
        FontSettingsDialog(
            current = fontSp,
            onDismiss = { showFontDialog = false },
            onConfirm = { size ->
                prefs.edit().putInt("font_sp", size).apply()
                fontSp = size
                showFontDialog = false
            },
        )
    }

    if (showShareSaveFirst) {
        AlertDialog(
            onDismissRequest = { showShareSaveFirst = false },
            title = { Text("先保存再分享") },
            text = { Text("有未保存的修改。分享的是文件内容，需要先保存修改才会包含在分享的文件里。") },
            confirmButton = {
                TextButton(
                    enabled = !saving,
                    onClick = {
                        showShareSaveFirst = false
                        save(overwrite = false) { shareCurrentDump() }
                    },
                ) { Text("另存副本并分享") }
            },
            dismissButton = {
                Row {
                    TextButton(
                        enabled = !saving,
                        onClick = {
                            showShareSaveFirst = false
                            shareCurrentDump()
                        },
                    ) { Text("直接分享原文件") }
                    TextButton(onClick = { showShareSaveFirst = false }) { Text("取消") }
                }
            },
        )
    }

    if (showWriteSaveFirst) {
        AlertDialog(
            onDismissRequest = { showWriteSaveFirst = false },
            title = { Text("先保存再写卡") },
            text = { Text("写卡使用的是文件内容，当前的修改需要先保存。建议另存副本，保留原文件。") },
            confirmButton = {
                TextButton(
                    enabled = !saving,
                    onClick = {
                        showWriteSaveFirst = false
                        save(overwrite = false) { showWriteConfirm = true }
                    },
                ) { Text("另存副本并继续") }
            },
            dismissButton = {
                Row {
                    TextButton(
                        enabled = !saving,
                        onClick = {
                            showWriteSaveFirst = false
                            showOverwriteConfirmation = true
                        },
                    ) { Text("覆盖原文件", color = MaterialTheme.colorScheme.error) }
                    TextButton(onClick = { showWriteSaveFirst = false }) { Text("取消") }
                }
            },
        )
    }

    if (showWriteConfirm) {
        AlertDialog(
            onDismissRequest = { showWriteConfirm = false },
            title = { Text("数据写卡") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text("来源文件：${currentDump.name}" + (currentDump.uid?.let { "（UID $it）" } ?: ""))
                    Text("写入会覆盖目标卡片数据，请确认目标卡片属于你且已放在天线上。")
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Checkbox(checked = writeUseKeyAuth, onCheckedChange = { writeUseKeyAuth = it })
                        Text("写有密卡（用配套密钥文件认证）", style = MaterialTheme.typography.bodySmall)
                    }
                    CurrentCardTarget(cardInfo["UID"])
                }
            },
            confirmButton = {
                TextButton(onClick = {
                    showWriteConfirm = false
                    val problem = bccProblem(currentDump)
                    if (problem != null) {
                        pendingWriteBccFix = problem
                    } else {
                        restoreToCard(vm, currentDump, writeUseKeyAuth)
                    }
                }) { Text("确认写入", color = MaterialTheme.colorScheme.error) }
            },
            dismissButton = {
                TextButton(onClick = { showWriteConfirm = false }) { Text("取消") }
            },
        )
    }

    pendingWriteBccFix?.let { problem ->
        AlertDialog(
            onDismissRequest = { pendingWriteBccFix = null },
            title = { Text("卡号 BCC 校验不符") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(problem)
                    Text("BCC 写错的卡无法通过防冲突，读卡器认不到这张卡。将先修复 dump 块 0 的 BCC 再写入。")
                }
            },
            confirmButton = {
                TextButton(onClick = {
                    pendingWriteBccFix = null
                    // 文件和内存里的块 0 一起修，保持一致
                    blocks.firstOrNull { it.blockNumber == 0 }?.let { b0 ->
                        MfcDump.checkBcc(b0.data)?.takeIf { !it.ok }?.let { info ->
                            applyByteEdit(0, 4, info.expected)
                            originalBlocks = copyBlocks(blocks)
                        }
                    }
                    if (fixBlock0Bcc(currentDump)) {
                        vm.postNotice("已修复 dump 块 0 的卡号 BCC 并写回文件")
                    }
                    restoreToCard(vm, currentDump, writeUseKeyAuth)
                }) { Text("修复并写入", color = MaterialTheme.colorScheme.error) }
            },
            dismissButton = {
                TextButton(onClick = { pendingWriteBccFix = null }) { Text("取消写入") }
            },
        )
    }

    if (showOverwriteConfirmation) {
        AlertDialog(
            onDismissRequest = { showOverwriteConfirmation = false },
            title = { Text("覆盖原始数据？") },
            text = { Text("将直接替换“${currentDump.name}”。此操作不可撤销，建议先选择“另存为副本”。") },
            confirmButton = {
                TextButton(enabled = !saving, onClick = { save(overwrite = true) }) {
                    Text("确认覆盖", color = MaterialTheme.colorScheme.error)
                }
            },
            dismissButton = {
                TextButton(onClick = { showOverwriteConfirmation = false }) { Text("取消") }
            },
        )
    }

    // ── 界面 ────────────────────────────────────────────────

    Scaffold(
        containerColor = PaperBg,
        topBar = {
            TopAppBar(
                title = { Text("数据编辑") },
                navigationIcon = {
                    IconButton(onClick = onBack) {
                        Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "返回")
                    }
                },
                actions = {
                    IconButton(onClick = { menuExpanded = true }) {
                        Icon(Icons.Filled.MoreVert, contentDescription = "更多操作")
                    }
                    DropdownMenu(
                        expanded = menuExpanded,
                        onDismissRequest = { menuExpanded = false },
                        modifier = Modifier.background(MenuBg),
                    ) {
                        MenuAction(Icons.Filled.Add, Color(0xFF66BB6A), "新建数据") {
                            menuExpanded = false; showNewDialog = true
                        }
                        MenuAction(Icons.Filled.FolderOpen, Color(0xFFFFB300), "打开数据") {
                            menuExpanded = false; showOpenDialog = true
                        }
                        MenuAction(Icons.Filled.Save, Color(0xFF42A5F5), "保存数据") {
                            menuExpanded = false; showSaveDialog = true
                        }
                        MenuAction(Icons.Filled.Analytics, Color(0xFFFF7043), "数据分析") {
                            menuExpanded = false; showAnalysis = true
                        }
                        MenuAction(Icons.Filled.Lock, Color(0xFF5C6BC0), "一键加密") {
                            menuExpanded = false; showEncryptDialog = true
                        }
                        MenuAction(Icons.AutoMirrored.Filled.CompareArrows, Color(0xFF26A69A), "数据对比") {
                            menuExpanded = false; showComparePicker = true
                        }
                        MenuAction(Icons.Filled.Nfc, Color(0xFF29B6F6), "数据写卡") {
                            menuExpanded = false; startWriteFlow()
                        }
                        MenuAction(Icons.Filled.FormatSize, Color(0xFF7E57C2), "字体设置") {
                            menuExpanded = false; showFontDialog = true
                        }
                        MenuAction(Icons.Filled.Share, Color(0xFF26C6DA), "分享数据") {
                            menuExpanded = false
                            if (hasChanges) showShareSaveFirst = true else shareCurrentDump()
                        }
                    }
                },
                colors = TopAppBarDefaults.topAppBarColors(
                    containerColor = MaterialTheme.colorScheme.primary,
                    titleContentColor = Color.White,
                    navigationIconContentColor = Color.White,
                    actionIconContentColor = Color.White,
                ),
            )
        },
    ) { padding ->
        if (parsedBlocks == null) {
            Column(
                Modifier
                    .fillMaxSize()
                    .padding(padding)
                    .padding(32.dp),
            ) {
                Text(
                    "无法解析该文件（支持 1K/4K .bin 或 .eml）",
                    color = MaterialTheme.colorScheme.error,
                )
            }
            return@Scaffold
        }

        val originalByBlock = originalBlocks.associateBy { it.blockNumber }
        val compareByBlock = compareBlocks?.associateBy { it.blockNumber }
        val blocksBySector = blocks.groupBy { it.sector }.toSortedMap()
        val sectorCount = (blocks.maxOfOrNull { it.sector } ?: 0) + 1
        val diffCount = compareByBlock?.let { cmp ->
            blocks.sumOf { b ->
                val other = cmp[b.blockNumber] ?: return@sumOf 0
                b.data.indices.count { b.data[it] != other.data[it] }
            }
        } ?: 0

        LazyColumn(
            Modifier
                .fillMaxSize()
                .padding(padding),
        ) {
            item(key = "header") {
                Column(
                    Modifier
                        .fillMaxWidth()
                        .padding(top = 6.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    Text(
                        currentDump.name,
                        style = MaterialTheme.typography.labelMedium,
                        color = SectorLabel,
                    )
                    Text(
                        "${if (blocks.size == 64) "1K" else "4K"} · $sectorCount 扇区 · ${blocks.size} 块" +
                            (currentDump.uid?.let { " · UID $it" } ?: ""),
                        style = MaterialTheme.typography.labelSmall,
                        color = SectorLabel,
                    )
                    Text(
                        if (hasChanges) "有未保存的修改（红色字节）· 点按字节编辑 · 长按复制整行"
                        else "点按字节编辑 · 长按复制整行",
                        style = MaterialTheme.typography.labelSmall,
                        color = if (hasChanges) ByteEdited else SectorLabel,
                    )
                    saveError?.let {
                        Text(
                            it,
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.error,
                        )
                    }
                }
            }

            if (compareBlocks != null) {
                item(key = "compare") {
                    Row(
                        Modifier
                            .fillMaxWidth()
                            .background(ByteDiff.copy(alpha = 0.12f))
                            .padding(horizontal = 12.dp, vertical = 2.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            "正在与 $compareName 对比：$diffCount 个字节不同（橙色）",
                            modifier = Modifier.weight(1f),
                            style = MaterialTheme.typography.labelSmall,
                            color = Color(0xFFE65100),
                        )
                        TextButton(onClick = {
                            compareBlocks = null
                            compareName = null
                        }) { Text("退出对比") }
                    }
                }
            }

            items(blocksBySector.keys.toList(), key = { it }) { sector ->
                Column(
                    Modifier
                        .fillMaxWidth()
                        .padding(top = 8.dp),
                ) {
                    Text(
                        "$sector 扇区",
                        Modifier.fillMaxWidth(),
                        textAlign = TextAlign.Center,
                        color = SectorLabel,
                        fontSize = (fontSp + 1).sp,
                        fontWeight = FontWeight.Medium,
                    )
                    blocksBySector.getValue(sector).forEach { block ->
                        HexBlockRow(
                            block = block,
                            original = originalByBlock[block.blockNumber],
                            compare = compareByBlock?.get(block.blockNumber),
                            fontSp = fontSp,
                            onEditByte = { index -> editingCell = block.blockNumber to index },
                            onCopy = {
                                clipboard.setText(AnnotatedString(block.hex()))
                                vm.postNotice("已复制扇区 ${block.sector} 块 ${block.index} 的数据")
                            },
                        )
                    }
                }
            }

            item(key = "bottom") { Spacer(Modifier.height(24.dp)) }
        }
    }
}

// ── 菜单与字节格 ────────────────────────────────────────────

@Composable
private fun MenuAction(
    icon: ImageVector,
    tint: Color,
    label: String,
    onClick: () -> Unit,
) {
    DropdownMenuItem(
        text = { Text(label, color = Color.White) },
        leadingIcon = { Icon(icon, contentDescription = null, tint = tint) },
        onClick = onClick,
    )
}

/** 单个字节的显示样式：差异 > 修改 > 角色色（卡号/BCC/密钥/控制位） > 零值灰 > 普通 */
private fun byteStyle(
    block: MfcDump.Block,
    index: Int,
    value: Int,
    edited: Boolean,
    diff: Boolean,
): Pair<Color, Boolean> {
    if (diff) return ByteDiff to true
    if (edited) return ByteEdited to true
    if (block.blockNumber == 0) {
        return when (index) {
            in 0..3 -> ByteUid to false
            4 -> ByteBcc to false
            else -> (if (value == 0) ByteZero else ByteNormal) to false
        }
    }
    if (block.isTrailer) {
        return when (index) {
            in 6..9 -> ByteAccess to false
            else -> ByteKey to false
        }
    }
    return (if (value == 0) ByteZero else ByteNormal) to false
}

@Composable
private fun HexBlockRow(
    block: MfcDump.Block,
    original: MfcDump.Block?,
    compare: MfcDump.Block?,
    fontSp: Int,
    onEditByte: (Int) -> Unit,
    onCopy: () -> Unit,
) {
    Row(
        Modifier
            .fillMaxWidth()
            .horizontalScroll(rememberScrollState())
            .padding(horizontal = 10.dp, vertical = 2.dp),
    ) {
        val gap = (fontSp * 0.35f).dp
        for (i in block.data.indices) {
            val value = block.data[i].toInt() and 0xFF
            val edited = original != null && i < original.data.size && original.data[i] != block.data[i]
            val diff = compare != null && i < compare.data.size && compare.data[i] != block.data[i]
            val (color, bold) = byteStyle(block, i, value, edited, diff)
            Text(
                "%02X".format(value),
                fontFamily = FontFamily.Monospace,
                fontSize = fontSp.sp,
                color = color,
                fontWeight = if (bold) FontWeight.Bold else FontWeight.Normal,
                modifier = Modifier.combinedClickable(
                    onClick = { onEditByte(i) },
                    onLongClick = onCopy,
                ),
            )
            if (i < block.data.size - 1) Spacer(Modifier.width(gap))
        }
    }
}

// ── 对话框 ──────────────────────────────────────────────────

/** 字节编辑器：点选字节后输入两位十六进制自动写入并前进到下一字节 */
@Composable
private fun ByteEditDialog(
    block: MfcDump.Block,
    startByte: Int,
    onApply: (byteIndex: Int, value: Int) -> Unit,
    onInspectAccessBits: () -> Unit,
    onDismiss: () -> Unit,
) {
    var byteIndex by remember(block.blockNumber) { mutableIntStateOf(startByte) }
    var input by remember { mutableStateOf("") }

    fun commit() {
        if (input.length == 2) onApply(byteIndex, input.toInt(16))
        input = ""
    }

    AlertDialog(
        onDismissRequest = onDismiss,
        title = {
            Text(
                "扇区 ${block.sector} · 块 ${block.index}" + when {
                    block.blockNumber == 0 -> "（块 0 · 卡号）"
                    block.isTrailer -> "（尾块 · 密钥/控制位）"
                    else -> ""
                },
            )
        },
        text = {
            Column {
                for (row in 0..1) {
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                        for (col in 0..7) {
                            val i = row * 8 + col
                            val selected = i == byteIndex
                            Text(
                                "%02X".format(block.data[i]),
                                fontFamily = FontFamily.Monospace,
                                fontSize = 15.sp,
                                color = if (selected) MaterialTheme.colorScheme.primary
                                else MaterialTheme.colorScheme.onSurface,
                                fontWeight = if (selected) FontWeight.Bold else FontWeight.Normal,
                                modifier = Modifier
                                    .background(
                                        if (selected) MaterialTheme.colorScheme.primary.copy(alpha = 0.15f)
                                        else Color.Transparent,
                                    )
                                    .clickable {
                                        commit()
                                        byteIndex = i
                                    }
                                    .padding(horizontal = 4.dp, vertical = 2.dp),
                            )
                        }
                    }
                    Spacer(Modifier.height(4.dp))
                }
                OutlinedTextField(
                    value = input,
                    onValueChange = { v ->
                        val filtered = v.filter { it.digitToIntOrNull(16) != null }.take(2).uppercase()
                        input = filtered
                        if (filtered.length == 2) {
                            onApply(byteIndex, filtered.toInt(16))
                            input = ""
                            if (byteIndex < 15) byteIndex++
                        }
                    },
                    label = { Text("第 ${byteIndex + 1}/16 字节（输入两位自动前进）") },
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(
                        capitalization = KeyboardCapitalization.Characters,
                        keyboardType = KeyboardType.Ascii,
                    ),
                    modifier = Modifier.fillMaxWidth(),
                )
                if (block.blockNumber == 0) {
                    val info = MfcDump.checkBcc(block.data)
                    if (info != null && !info.ok) {
                        Spacer(Modifier.height(6.dp))
                        Text(
                            "卡号 BCC 校验不符：当前 %02X，应为 %02X".format(info.actual, info.expected),
                            color = MaterialTheme.colorScheme.error,
                            style = MaterialTheme.typography.bodySmall,
                        )
                        TextButton(onClick = { onApply(4, info.expected) }) { Text("修复 BCC") }
                    }
                }
                if (block.isTrailer) {
                    Spacer(Modifier.height(6.dp))
                    Text(
                        "尾块 = KeyA + 控制位 + KeyB；控制位写错可能永久锁死扇区。",
                        color = MaterialTheme.colorScheme.error,
                        style = MaterialTheme.typography.bodySmall,
                    )
                    TextButton(onClick = onInspectAccessBits) { Text("解码访问位") }
                }
            }
        },
        confirmButton = {
            TextButton(onClick = {
                commit()
                onDismiss()
            }) { Text("完成") }
        },
        dismissButton = {
            Row {
                TextButton(onClick = {
                    commit()
                    if (byteIndex > 0) byteIndex--
                }) { Text("上一字节") }
                TextButton(onClick = {
                    commit()
                    if (byteIndex < 15) byteIndex++
                }) { Text("下一字节") }
            }
        },
    )
}

/** 新建空白数据：1K 或 4K，数据块全 0、尾块出厂默认密钥 */
@Composable
private fun NewDataDialog(onDismiss: () -> Unit, onConfirm: (fourK: Boolean) -> Unit) {
    var fourK by remember { mutableStateOf(false) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("新建数据") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    RadioButton(selected = !fourK, onClick = { fourK = false })
                    Text("Mifare Classic 1K（16 扇区）")
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    RadioButton(selected = fourK, onClick = { fourK = true })
                    Text("Mifare Classic 4K（40 扇区）")
                }
                Text(
                    "空白数据：数据块全 0，所有扇区密钥为出厂默认 FFFFFFFFFFFF，控制位 FF078069。",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.outline,
                )
            }
        },
        confirmButton = {
            TextButton(onClick = { onConfirm(fourK) }) { Text("新建") }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) { Text("取消") }
        },
    )
}

/** 数据选择列表（打开数据 / 数据对比共用） */
@Composable
private fun OpenDataDialog(
    title: String = "打开数据",
    dumps: List<DumpFile>,
    onDismiss: () -> Unit,
    onSelect: (DumpFile) -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(title) },
        text = {
            if (dumps.isEmpty()) {
                Text(
                    "没有其他 M1 数据文件\n可先在「数据管理」导入或读取卡片",
                    color = MaterialTheme.colorScheme.outline,
                )
            } else {
                LazyColumn(Modifier.heightIn(max = 360.dp)) {
                    items(dumps, key = { it.file.absolutePath }) { item ->
                        Text(
                            item.name,
                            fontFamily = FontFamily.Monospace,
                            style = MaterialTheme.typography.bodySmall,
                            modifier = Modifier
                                .fillMaxWidth()
                                .clickable { onSelect(item) }
                                .padding(vertical = 10.dp, horizontal = 4.dp),
                        )
                    }
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) { Text("取消") }
        },
    )
}

/** 数据分析：文件信息 + 每个扇区的密钥/控制位概览 */
@Composable
private fun AnalysisDialog(fileName: String, blocks: List<MfcDump.Block>, onDismiss: () -> Unit) {
    val sectors = blocks.groupBy { it.sector }.toSortedMap()
    val block0 = blocks.firstOrNull { it.blockNumber == 0 }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("数据分析") },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState())) {
                Text(fileName, style = MaterialTheme.typography.labelLarge)
                Text(
                    "${if (blocks.size == 64) "Mifare Classic 1K" else "Mifare Classic 4K"} · " +
                        "${sectors.size} 扇区 · ${blocks.size} 块",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.outline,
                )
                if (block0 != null) {
                    val bcc = MfcDump.checkBcc(block0.data)
                    Text(
                        "UID ${block0.data.copyOfRange(0, 4).joinToString("") { "%02X".format(it) }}" +
                            (bcc?.let {
                                " · BCC " + if (it.ok) "正确" else "错误（应为 %02X）".format(it.expected)
                            } ?: ""),
                        style = MaterialTheme.typography.bodySmall,
                        color = if (bcc?.ok == false) MaterialTheme.colorScheme.error
                        else MaterialTheme.colorScheme.outline,
                    )
                }
                Spacer(Modifier.height(8.dp))
                sectors.forEach { (sector, sectorBlocks) ->
                    val trailer = sectorBlocks.firstOrNull { it.isTrailer } ?: return@forEach
                    val decoded = AccessBits.decode(trailer.data)
                    Column(Modifier.padding(vertical = 3.dp)) {
                        Text(
                            "扇区 %02d  A %s  B %s".format(sector, trailer.keyA(), trailer.keyB()),
                            fontFamily = FontFamily.Monospace,
                            style = MaterialTheme.typography.bodySmall,
                        )
                        Text(
                            buildString {
                                append("控制位 ${trailer.accessBits()}")
                                when {
                                    decoded == null -> append("（无法解析）")
                                    !decoded.valid -> append("（校验位不一致）")
                                    else -> decoded.dataPerms.firstOrNull()?.let { p ->
                                        append(" · 数据块 读:${p.read} 写:${p.write}")
                                    }
                                }
                            },
                            style = MaterialTheme.typography.labelSmall,
                            color = if (decoded == null || !decoded.valid) MaterialTheme.colorScheme.error
                            else MaterialTheme.colorScheme.outline,
                        )
                    }
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) { Text("关闭") }
        },
    )
}

/** 一键加密：批量修改数据内所有扇区的 KeyA/KeyB（控制位不变，保存后才写入文件） */
@Composable
private fun EncryptKeysDialog(
    onDismiss: () -> Unit,
    onConfirm: (keyA: String, keyB: String, onlyDefault: Boolean) -> Unit,
) {
    var keyA by remember { mutableStateOf("") }
    var keyB by remember { mutableStateOf("") }
    var sameKey by remember { mutableStateOf(true) }
    var onlyDefault by remember { mutableStateOf(false) }
    val valid = keyA.length == 12 && (sameKey || keyB.length == 12)
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("一键加密") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                OutlinedTextField(
                    value = keyA,
                    onValueChange = { keyA = it.filter { c -> c in "0123456789abcdefABCDEF" }.take(12).uppercase() },
                    label = { Text("KeyA（12 位十六进制）") },
                    singleLine = true,
                )
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(checked = sameKey, onCheckedChange = { sameKey = it })
                    Text("KeyB 与 KeyA 相同", style = MaterialTheme.typography.bodySmall)
                }
                if (!sameKey) {
                    OutlinedTextField(
                        value = keyB,
                        onValueChange = { keyB = it.filter { c -> c in "0123456789abcdefABCDEF" }.take(12).uppercase() },
                        label = { Text("KeyB（12 位十六进制）") },
                        singleLine = true,
                    )
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(checked = onlyDefault, onCheckedChange = { onlyDefault = it })
                    Text("仅修改当前为默认密钥的扇区", style = MaterialTheme.typography.bodySmall)
                }
                Text(
                    "只修改当前编辑的数据（控制位不变），保存并写卡后才对卡片生效。",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.error,
                )
            }
        },
        confirmButton = {
            TextButton(
                enabled = valid,
                onClick = { onConfirm(keyA, if (sameKey) keyA else keyB, onlyDefault) },
            ) { Text("应用") }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) { Text("取消") }
        },
    )
}

/** 字体设置：调整数据区字号并持久化 */
@Composable
private fun FontSettingsDialog(current: Int, onDismiss: () -> Unit, onConfirm: (Int) -> Unit) {
    var size by remember { mutableFloatStateOf(current.toFloat()) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("字体设置") },
        text = {
            Column {
                Text("字号：${size.toInt()} sp", style = MaterialTheme.typography.bodySmall)
                Slider(
                    value = size,
                    onValueChange = { size = it },
                    valueRange = 10f..20f,
                    steps = 9,
                )
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.Center) {
                    Text(
                        "8A F1 20 71 FF 07 80 69",
                        fontFamily = FontFamily.Monospace,
                        fontSize = size.toInt().sp,
                        color = ByteNormal,
                    )
                }
            }
        },
        confirmButton = {
            TextButton(onClick = { onConfirm(size.toInt()) }) { Text("完成") }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) { Text("取消") }
        },
    )
}

@Composable
private fun AccessBitsDialog(block: MfcDump.Block, onDismiss: () -> Unit, onCopy: () -> Unit) {
    val decoded = remember(block.data) { AccessBits.decode(block.data) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("扇区 ${block.sector} 权限解码") },
        text = {
            if (decoded == null) {
                Text("无法解析该尾块")
            } else {
                Column {
                    Text(
                        "控制位 ${block.accessBits()}（C1C2C3: ${decoded.bits.joinToString(" ") { it.toString(2).padStart(3, '0') }}）",
                        fontFamily = FontFamily.Monospace,
                        style = MaterialTheme.typography.bodySmall,
                    )
                    if (!decoded.valid) {
                        Spacer(Modifier.height(4.dp))
                        Text(
                            "反向校验位不一致，控制位数据可能损坏",
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.error,
                        )
                    }
                    Spacer(Modifier.height(10.dp))
                    decoded.dataPerms.forEachIndexed { index, permission ->
                        Text(
                            "块 $index  读:${permission.read} 写:${permission.write} 加:${permission.incr} 减:${permission.decr}",
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                    Spacer(Modifier.height(6.dp))
                    decoded.trailerLines.forEach { Text(it, style = MaterialTheme.typography.bodySmall) }
                    Spacer(Modifier.height(6.dp))
                    Text(
                        if (decoded.keyBUsable) "KeyB 不可读，可用于认证"
                        else "KeyB 明文可读，不能再用于认证（读卡器只能用 KeyA）",
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.outline,
                    )
                }
            }
        },
        confirmButton = { TextButton(onClick = onCopy) { Text("复制尾块") } },
        dismissButton = { TextButton(onClick = onDismiss) { Text("关闭") } },
    )
}

private fun copyBlocks(blocks: List<MfcDump.Block>): List<MfcDump.Block> =
    blocks.map { MfcDump.Block(it.sector, it.index, it.data.copyOf()) }

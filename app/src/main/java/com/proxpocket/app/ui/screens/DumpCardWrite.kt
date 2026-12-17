package com.proxpocket.app.ui.screens

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import com.proxpocket.app.Pm3ViewModel
import com.proxpocket.app.pm3.DumpFile
import com.proxpocket.app.pm3.MfcDump

/** 用 dump 文件 restore 到卡片；useKeyAuth=true 时用配套密钥文件认证（写有密卡） */
internal fun restoreToCard(vm: Pm3ViewModel, dump: DumpFile, useKeyAuth: Boolean) {
    val dumpPath = dump.file.absolutePath
    val uidArg = dump.uid?.let { "--uid $it" } ?: ""
    val sizeFlag = if ((MfcDump.parse(dump.file)?.size ?: 64) > 64) "--4k" else "--1k"
    val cmd = buildString {
        append("hf mf restore $sizeFlag $uidArg -f \"$dumpPath\"")
        if (useKeyAuth) {
            val keyFile = dump.uid?.let { uid ->
                dump.file.parentFile?.listFiles()?.firstOrNull {
                    it.name.startsWith("hf-mf-$uid-key") && it.extension == "bin"
                }
            }
            if (keyFile != null) {
                append(" -k \"${keyFile.absolutePath}\" --ka")
            }
        }
    }
    vm.exec(cmd)
}

/** 校验 dump 块 0 的卡号 BCC，不符时返回说明文本；无法解析或校验正常返回 null */
internal fun bccProblem(dump: DumpFile): String? {
    val blocks = MfcDump.parse(dump.file) ?: return null
    val b0 = blocks.firstOrNull { it.blockNumber == 0 } ?: return null
    val info = MfcDump.checkBcc(b0.data) ?: return null
    if (info.ok) return null
    val uidHex = b0.data.copyOfRange(0, 4).joinToString("") { "%02X".format(it) }
    return "dump 文件块 0 的卡号 $uidHex 与 BCC 校验不符：文件里是 %02X，按卡号算出应为 %02X。"
        .format(info.actual, info.expected)
}

/** 修正 32 位十六进制块 0 的 BCC；无需修正或无法解析返回 null，否则返回修正后的十六进制 */
internal fun fixBccHex(blockHex: String): String? {
    if (blockHex.length != 32) return null
    val bytes = runCatching {
        blockHex.chunked(2).map { it.toInt(16).toByte() }.toByteArray()
    }.getOrNull() ?: return null
    val info = MfcDump.checkBcc(bytes) ?: return null
    if (info.ok) return null
    bytes[4] = info.expected.toByte()
    return bytes.joinToString("") { "%02X".format(it) }
}

/** 把 dump 文件块 0 的 BCC 修复为按卡号算出的正确值并写回文件；无需修复或无法解析返回 false */
internal fun fixBlock0Bcc(dump: DumpFile): Boolean {
    val blocks = MfcDump.parse(dump.file) ?: return false
    val b0 = blocks.firstOrNull { it.blockNumber == 0 } ?: return false
    val info = MfcDump.checkBcc(b0.data) ?: return false
    if (info.ok) return false
    b0.data[4] = info.expected.toByte()
    val asEml = dump.file.extension.equals("eml", true)
    dump.file.writeBytes(MfcDump.encode(blocks, asEml))
    return true
}

/** 写卡类对话框里的目标卡提示（最近识别到的 UID） */
@Composable
internal fun CurrentCardTarget(uid: String?) {
    Text(
        uid?.let { "最近识别的目标卡：UID $it。操作前请确认天线上仍是这张卡。" }
            ?: "尚未识别目标卡。请先确认目标卡已放在天线上；操作前建议先识卡。",
        style = MaterialTheme.typography.bodySmall,
        color = if (uid == null) MaterialTheme.colorScheme.error
        else MaterialTheme.colorScheme.outline,
    )
}

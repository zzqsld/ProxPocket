package com.proxpocket.app.pm3

/** `hf 14a list` / `hf mf list` 等轨迹输出的解析与中文注解 */
object TraceParser {

    data class Frame(
        val index: Int,
        val start: Long,
        val end: Long,
        val isReader: Boolean,   // Rdr=读卡器发出, Tag=卡片应答
        val data: String,        // 清理后的十六进制（去掉奇偶校验标记）
        val annotation: String,  // pm3 原始注解（可能为空）
    ) {
        /** 13.56MHz 时钟周期换算成微秒 */
        val durationUs: Double get() = (end - start) / 13.56
    }

    /**
     * 解析轨迹列表文本。识别不到任何帧时返回空列表。
     * 行格式：`  Start |    End | Src | Data | CRC | Annotation`
     */
    fun parse(output: String): List<Frame> {
        val frames = mutableListOf<Frame>()
        output.lineSequence().forEach { line ->
            if (line.count { it == '|' } < 4) return@forEach
            val parts = line.split('|').map { it.trim() }
            if (parts.size < 4) return@forEach
            val start = parts[0].toLongOrNull() ?: return@forEach
            val end = parts[1].toLongOrNull() ?: return@forEach
            val src = parts[2]
            if (src != "Rdr" && src != "Tag") return@forEach
            // 清理数据列：去掉 CRC 括号 [AD 87]、短帧位数标记 52(7)、奇偶校验 ! 和短字节 '
            val data = parts[3]
                .replace(Regex("""\[[0-9A-Fa-f ]*]"""), "")
                .replace(Regex("""\(\d+\)"""), "")
                .replace("!", "")
                .replace("'", "")
                .replace(Regex("\\s+"), " ")
                .trim()
            if (data.isEmpty()) return@forEach
            val annotation = parts.getOrNull(5)?.trim().orEmpty()
            frames += Frame(frames.size, start, end, src == "Rdr", data, annotation)
        }
        return frames
    }

    /** 帧含义的中文解释 */
    fun explain(f: Frame): String {
        val a = f.annotation.uppercase()
        val bytes = f.data.split(' ')
        val b0 = bytes.firstOrNull()?.uppercase() ?: ""
        val b1 = bytes.getOrNull(1)?.uppercase() ?: ""
        return when {
            a.contains("WUPA") -> "唤醒卡片（WUPA）"
            a.contains("REQA") -> "寻卡请求（REQA）"
            a.contains("ANTICOLL") -> "防冲突：读取卡号（UID）"
            a.contains("SELECT") -> "选卡：锁定目标卡"
            a.contains("AUTH") && a.contains("-B") -> "用密钥 B 认证扇区"
            a.contains("AUTH") -> "用密钥 A 认证扇区"
            a.contains("HALT") -> "停机：卡片进入休眠"
            a.contains("RATS") -> "请求 ATS：切换到 ISO14443-4 协议"
            a.contains("PPS") -> "协议参数选择（提速）"
            a.contains("READ") -> "读数据块"
            a.contains("WRITE") -> "写数据块"
            a.contains("INCREMENT") -> "值块：加值"
            a.contains("DECREMENT") -> "值块：扣款"
            a.contains("RESTORE") -> "值块：恢复"
            a.contains("TRANSFER") -> "值块：写入生效"
            a.contains("I-BLOCK") || a.startsWith("IBS") -> "ISO14443-4 数据块（APDU）"
            a.contains("R-BLOCK") -> "ISO14443-4 确认块"
            a.contains("S-BLOCK") || a.contains("DESELECT") -> "取消选择"
            a.contains("ATS") -> "ATS 应答（卡片能力信息）"
            a.isNotBlank() -> f.annotation
            // pm3 没给注解时按首字节猜
            f.isReader && b0 == "52" -> "唤醒卡片（WUPA）"
            f.isReader && b0 == "26" -> "寻卡请求（REQA）"
            f.isReader && b0 == "93" && b1 == "20" -> "防冲突第 1 级：读卡号"
            f.isReader && b0 == "93" && b1 == "70" -> "选卡第 1 级"
            f.isReader && b0 == "95" && b1 == "20" -> "防冲突第 2 级：读卡号"
            f.isReader && b0 == "95" && b1 == "70" -> "选卡第 2 级"
            f.isReader && b0 == "97" && b1 == "20" -> "防冲突第 3 级：读卡号"
            f.isReader && b0 == "97" && b1 == "70" -> "选卡第 3 级"
            f.isReader && b0 == "60" -> "密钥 A 认证（扇区拖车块 ${b1.toIntOrNull(16)?.div(4) ?: "?"})"
            f.isReader && b0 == "61" -> "密钥 B 认证（扇区拖车块 ${b1.toIntOrNull(16)?.div(4) ?: "?"})"
            f.isReader && b0 == "30" -> "读块 $b1"
            f.isReader && (b0 == "A0" || b0 == "A2") -> "写块 $b1"
            f.isReader && b0 == "50" -> "停机：卡片休眠"
            f.isReader && b0 == "E0" -> "RATS：切换到 ISO14443-4"
            f.isReader && b0 == "C2" -> "取消选择"
            f.isReader -> "读卡器指令"
            else -> "卡片应答"
        }
    }
}

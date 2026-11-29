namespace ProxPocket.Core.Services;

/// <summary>
/// 暴力破解密钥生成器：按模式惰性产出候选 M1 密钥（12 位 hex，不含空格）。
/// 所有生成器都是流式的，配合 <see cref="Batches"/> 分批落盘，内存占用与批次大小无关。
/// </summary>
public static class BruteKeyGenerator
{
    /// <summary>十六进制顺序：[start, end]，按数值递增。end 可以是 0xFFFFFFFFFFFF。</summary>
    public static IEnumerable<string> HexSequence(ulong start, ulong end)
    {
        for (var k = start;; k++)
        {
            yield return k.ToString("X12");
            if (k == end || k == 0xFFFFFFFFFFFF) yield break;
        }
    }

    /// <summary>十进制数字串：n 补零成 12 位十进制（字符全是 0-9，天然是合法 hex）。卡号式密钥最常见。</summary>
    public static IEnumerable<string> BcdSequence(ulong start, ulong end)
    {
        for (var n = start;; n++)
        {
            yield return n.ToString("D12");
            if (n == end || n == 999999999999UL) yield break;
        }
    }

    /// <summary>
    /// 日期密钥：每个合法日期生成 4 种常见排布——YYMMDD000000、000000YYMMDD、
    /// 20YYMMDD0000、19YYMMDD0000（生日/年份当密钥是国内系统的常见习惯）。
    /// </summary>
    public static IEnumerable<string> DateKeys(int startYear, int endYear)
    {
        for (var year = startYear; year <= endYear; year++)
        {
            var yy = (year % 100).ToString("D2");
            for (var month = 1; month <= 12; month++)
            {
                var days = DateTime.DaysInMonth(year, month);
                for (var day = 1; day <= days; day++)
                {
                    var ymd = $"{yy}{month:D2}{day:D2}";
                    yield return ymd + "000000";
                    yield return "000000" + ymd;
                    yield return "20" + ymd + "0000";
                    yield return "19" + ymd + "0000";
                }
            }
        }
    }

    /// <summary>
    /// 手机号段：前缀 130–199，格式 "0"+前缀+中段0000+尾号。
    /// 例如前缀 130 尾号 1234 → 013000001234。很多小区门禁拿业主手机号当密钥。
    /// </summary>
    public static IEnumerable<string> PhoneKeys(int middleFrom, int middleTo)
    {
        for (var prefix = 130; prefix <= 199; prefix++)
        {
            for (var suffix = middleFrom; suffix <= middleTo; suffix++)
            {
                yield return $"0{prefix}0000{suffix:D4}";
            }
        }
    }

    /// <summary>
    /// 常见模式：字节重复、双字节循环、递增/递减顺子、镜像、以及 A0A1A2 这类厂商顺子。
    /// 内部去重，总量约一万以内。
    /// </summary>
    public static IEnumerable<string> PatternKeys()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Emit(string key)
        {
            return seen.Add(key);
        }

        for (var b = 0; b <= 0xFF; b++)
        {
            var k = $"{b:X2}{b:X2}{b:X2}{b:X2}{b:X2}{b:X2}";
            if (Emit(k)) yield return k;
        }

        // 双字节循环 ABABABABABAB：A、B 取常用值集合
        var pool = new List<byte>();
        for (byte b = 0; b <= 0x0F; b++) pool.Add(b);
        for (var b = 0x10; b <= 0x90; b += 0x10) pool.Add((byte)b);
        for (var b = 0xF0; b <= 0xFF; b++) pool.Add((byte)b);
        pool.Add(0xAA); pool.Add(0xBB); pool.Add(0x99); pool.Add(0x88);
        pool.Add(0x77); pool.Add(0x66); pool.Add(0x55); pool.Add(0x12); pool.Add(0x21);
        foreach (var a in pool)
        {
            foreach (var c in pool)
            {
                if (a == c) continue;
                var k = $"{a:X2}{c:X2}{a:X2}{c:X2}{a:X2}{c:X2}";
                if (Emit(k)) yield return k;
            }
        }

        // 递增/递减顺子
        for (var s = 0; s <= 0xFA; s++)
        {
            var k = $"{s:X2}{s + 1:X2}{s + 2:X2}{s + 3:X2}{s + 4:X2}{s + 5:X2}";
            if (Emit(k)) yield return k;
        }
        for (var s = 0x05; s <= 0xFF; s++)
        {
            var k = $"{s:X2}{s - 1:X2}{s - 2:X2}{s - 3:X2}{s - 4:X2}{s - 5:X2}";
            if (Emit(k)) yield return k;
        }

        // 镜像 ABCCBA（小值域，避免模式桶膨胀到十万级）
        var mirrorPool = pool.Take(20).ToList();
        foreach (var a in mirrorPool)
        {
            foreach (var b in mirrorPool)
            {
                foreach (var c in mirrorPool)
                {
                    var k = $"{a:X2}{b:X2}{c:X2}{c:X2}{b:X2}{a:X2}";
                    if (Emit(k)) yield return k;
                }
            }
        }

        // 厂商顺子：起始字节高位扫一遍（A0A1A2A3A4A5 这类）
        for (var high = 0x0; high <= 0xF; high++)
        {
            var s = high << 4;
            var k = $"{s:X2}{s + 1:X2}{s + 2:X2}{s + 3:X2}{s + 4:X2}{s + 5:X2}";
            if (Emit(k)) yield return k;
            k = $"{high:X1}{0:X1}{high:X1}{1:X1}{high:X1}{2:X1}{high:X1}{3:X1}{high:X1}{4:X1}{high:X1}{5:X1}";
            if (Emit(k)) yield return k;
        }
    }

    /// <summary>ASCII 数字密钥："000000"–"999999" 六个数字字符的 ASCII 字节（如 "123456" → 313233343536）。</summary>
    public static IEnumerable<string> AsciiDigitKeys(int start, int end)
    {
        for (var n = start; n <= end && n <= 999999; n++)
        {
            var s = n.ToString("D6");
            yield return string.Concat(s.Select(c => $"3{c}"));
            if (n == 999999) yield break;
        }
    }

    /// <summary>把任意密钥流切成固定大小的批次。</summary>
    public static IEnumerable<IReadOnlyList<string>> Batches(IEnumerable<string> source, int batchSize)
    {
        var batch = new List<string>(batchSize);
        foreach (var key in source)
        {
            batch.Add(key);
            if (batch.Count < batchSize) continue;
            yield return batch;
            batch = new List<string>(batchSize);
        }
        if (batch.Count > 0) yield return batch;
    }
}

using System.Text.RegularExpressions;
using ProxPocket.Core.Transport;

namespace ProxPocket.Core.Services;

public sealed record FoundKey(int Sector, string? KeyA, string? KeyB, int ResultA, int ResultB);

public static partial class MifareKeyTableParser
{
    public static IReadOnlyList<FoundKey> Parse(string output)
    {
        var list = new List<FoundKey>();
        // 客户端真实输出每行都带 [+] / [-] 标签，可能还有 ANSI 颜色码，先去掉再匹配。
        foreach (Match m in RowRegex().Matches(Pm3OutputParser.StripAnsi(output)))
        {
            if (!int.TryParse(m.Groups["sector"].Value, out var sector)) continue;
            // 未知密钥在表里是 "------------"，不能走 HexUtil.Normalize（会被补零成 000000000000 当成密钥）。
            var keyA = ReadKey(m, "keyA");
            var keyB = ReadKey(m, "keyB");
            var resA = ReadResult(m, "resA", keyA);
            var resB = ReadResult(m, "resB", keyB);
            list.Add(new FoundKey(sector, keyA, keyB, resA, resB));
        }
        return list;
    }

    private static string? ReadKey(Match match, string group)
    {
        var raw = match.Groups[group].Value.Trim();
        return raw.Length == 12 && raw.All(Uri.IsHexDigit) ? raw.ToUpperInvariant() : null;
    }

    private static int ReadResult(Match match, string group, string? key)
    {
        var raw = match.Groups[group].Value.Trim();
        if (int.TryParse(raw, out var value)) return value;
        return key is null ? 0 : 1;
    }

    [GeneratedRegex(
        @"^(?:\[[+=\-?!]\]|\s)*(?<sector>\d{1,3})\s*\|\s*(?<block>\d{1,3})\s*\|\s*(?<keyA>[0-9A-Fa-f-]{12})\s*\|\s*(?<resA>.{1,3})\s*\|\s*(?<keyB>[0-9A-Fa-f-]{12})\s*\|\s*(?<resB>.{1,3})\s*$",
        RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex RowRegex();
}

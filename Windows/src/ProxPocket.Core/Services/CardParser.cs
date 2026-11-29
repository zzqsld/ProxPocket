using System.Text.RegularExpressions;
using ProxPocket.Core.Models;

namespace ProxPocket.Core.Services;

public static partial class CardParser
{
    public static CardInfo Parse14aReader(string output)
    {
        var uid = Normalize(FirstMatch(UidRegex(), output));
        var atqa = Normalize(FirstMatch(AtqaRegex(), output));
        var sak = Normalize(FirstMatch(SakRegex(), output));
        var type = GuessType(output, uid, atqa, sak);
        return new CardInfo("ISO14443-A", uid.Length == 0 ? null : uid, atqa.Length == 0 ? null : atqa, sak.Length == 0 ? null : sak, null, type, FirstMatch(TagRegex(), output), 16, TypeToBlockCount(type));
    }

    public static CardInfo Parse15Reader(string output)
    {
        var uid = Normalize(FirstMatch(UidRegex(), output));
        var dsfid = Normalize(FirstMatch(DsfidRegex(), output));
        var afi = Normalize(FirstMatch(AfiRegex(), output));
        var type = FirstMatch(IcRegex(), output) ?? "ISO15693";
        return new CardInfo("ISO15693", uid.Length == 0 ? null : uid, null, null, null, type, $"DSFID {dsfid} AFI {afi}", 4, 0);
    }

    /// <summary>
    /// 解析 `hf search` 的输出。它会依次尝试 14A / 14B / ISO15693 / FeliCa / iCLASS 等全部 13.56 MHz 卡型，
    /// 命中后打印 `Valid <类型> tag found`；14A 卡还带 UID/ATQA/SAK 和 Possible types。
    /// 这里只读取类型和 UID，不发额外命令。
    /// </summary>
    public static CardInfo ParseHfSearch(string output)
    {
        var protocols = SearchProtocolRegex().Matches(output)
            .Select(m => m.Groups[1].Value.Replace(" tag / ", " / ", StringComparison.OrdinalIgnoreCase).Trim())
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var atqa = Normalize(FirstMatch(AtqaRegex(), output));
        var sak = Normalize(FirstMatch(SakRegex(), output));
        var uid = Normalize(FirstMatch(UidRegex(), output));
        if (uid.Length == 0) uid = Normalize(FirstMatch(FelicaIdmRegex(), output));
        if (uid.Length == 0) uid = Normalize(FirstMatch(CsnRegex(), output));

        var has14a = protocols.Any(p => p.Contains("14443-A", StringComparison.OrdinalIgnoreCase));
        var type = has14a ? GuessType(output, uid, atqa, sak) : protocols.FirstOrDefault();
        var protocolText = protocols.Count == 0 ? "HF" : string.Join(" + ", protocols);
        var tagText = protocols.Count == 0 ? null : $"hf search: {protocolText}";
        return new CardInfo(protocolText, uid.Length == 0 ? null : uid,
            atqa.Length == 0 ? null : atqa, sak.Length == 0 ? null : sak, null, type, tagText,
            16, TypeToBlockCount(type));
    }

    private static string GuessType(string output, string uid, string atqa, string sak)
    {
        if (output.Contains("MIFARE Classic 4K", StringComparison.OrdinalIgnoreCase) || sak.Equals("18", StringComparison.OrdinalIgnoreCase)) return "M1 4K";
        if (output.Contains("MIFARE Classic 2K", StringComparison.OrdinalIgnoreCase) || sak.Equals("12", StringComparison.OrdinalIgnoreCase)) return "M1 2K";
        if (output.Contains("MIFARE Classic 1K", StringComparison.OrdinalIgnoreCase) || sak.Equals("08", StringComparison.OrdinalIgnoreCase)) return "M1 1K";
        if (output.Contains("Mini", StringComparison.OrdinalIgnoreCase) || sak.Equals("09", StringComparison.OrdinalIgnoreCase)) return "M1 Mini";
        if (output.Contains("Ultralight", StringComparison.OrdinalIgnoreCase) || output.Contains("NTAG", StringComparison.OrdinalIgnoreCase)) return "Ultralight/NTAG";
        if (output.Contains("DESFire", StringComparison.OrdinalIgnoreCase)) return "DESFire";
        if (output.Contains("MIFARE Plus", StringComparison.OrdinalIgnoreCase)) return "MIFARE Plus";
        if (!string.IsNullOrEmpty(sak) && sak != "08" && sak != "18" && sak != "09" && sak != "12" && (sak.EndsWith("00", StringComparison.Ordinal) || sak.Length == 2)) return "CPU/HF";
        if (!string.IsNullOrEmpty(atqa) && atqa.EndsWith("44", StringComparison.Ordinal)) return "M1";
        return "HF";
    }

    private static int TypeToBlockCount(string? type) => type switch
    {
        "M1 Mini" => 20,
        "M1 1K" => 64,
        "M1 2K" => 128,
        "M1 4K" => 256,
        _ => 0
    };

    private static string Normalize(string? value) => HexUtil.Normalize(value);

    [GeneratedRegex(@"UID\s*(?:\.{2,}|[:=])\s*([0-9A-Fa-f ]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex UidRegex();

    [GeneratedRegex(@"ATQA\s*[:=]\s*([0-9A-Fa-f ]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AtqaRegex();

    [GeneratedRegex(@"SAK\s*[:=]\s*([0-9A-Fa-f]{2})", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SakRegex();

    [GeneratedRegex(@"(?:Tag|Card|Type)\s*[:=]\s*(.+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"Valid\s+(.*?)\s+tag\s+found", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SearchProtocolRegex();

    [GeneratedRegex(@"IDm\s*(?:\.{2,}|[:=])\s*([0-9A-Fa-f ]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex FelicaIdmRegex();

    [GeneratedRegex(@"CSN\s*(?:\.{2,}|[:=])\s*([0-9A-Fa-f ]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CsnRegex();

    [GeneratedRegex(@"DSFID\s*[:=]\s*([0-9A-Fa-f]{2})", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DsfidRegex();

    [GeneratedRegex(@"AFI\s*[:=]\s*([0-9A-Fa-f]{2})", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AfiRegex();

    [GeneratedRegex(@"(?:IC|Manufacturer|Tag type)\s*[:=]\s*(.+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex IcRegex();

    private static string FirstMatch(Regex regex, string text) => regex.Match(text).Groups[1].Value;
}

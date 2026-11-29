using System.Text.RegularExpressions;
using ProxPocket.Core.Models;
using ProxPocket.Core.Transport;

namespace ProxPocket.Core.Services;

/// <summary>
/// 解析 `hf mf info` 的输出。各节顺序固定：ISO14443 → Keys → Fingerprint → Magic → PRNG，
/// 每行都带 `[+] ` / `[=] ` 日志前缀，且可能夹 ANSI 颜色码。
/// </summary>
public static partial class MfcInfoParser
{
    public static MfcCardInfo Parse(string output)
    {
        var info = new MfcCardInfo();
        var section = "";
        foreach (var raw in output.Split('\n'))
        {
            var line = StripTag(Pm3OutputParser.StripAnsi(raw));
            if (line.Length == 0) continue;

            if (line.Contains("--- ISO14443", StringComparison.OrdinalIgnoreCase)) { section = "iso"; continue; }
            if (line.Contains("--- Keys Information", StringComparison.OrdinalIgnoreCase)) { section = "keys"; continue; }
            if (line.Contains("--- Fingerprint", StringComparison.OrdinalIgnoreCase)) { section = "fingerprint"; continue; }
            if (line.Contains("--- Magic Tag", StringComparison.OrdinalIgnoreCase)) { section = "magic"; continue; }
            if (line.Contains("--- PRNG", StringComparison.OrdinalIgnoreCase)) { section = "prng"; continue; }

            var uid = UidRegex().Match(line);
            if (uid.Success)
            {
                info.Uid = string.Concat(uid.Groups["bytes"].Value.Where(Uri.IsHexDigit)).ToUpperInvariant();
                continue;
            }

            var atqa = AtqaRegex().Match(line);
            if (atqa.Success)
            {
                info.Atqa = string.Concat(atqa.Groups["bytes"].Value.Where(Uri.IsHexDigit)).ToUpperInvariant();
                continue;
            }

            var sak = SakRegex().Match(line);
            if (sak.Success)
            {
                info.Sak = sak.Groups["sak"].Value.ToUpperInvariant();
                continue;
            }

            if (line.Contains("loaded ", StringComparison.Ordinal) && line.Contains(" user keys", StringComparison.Ordinal))
            {
                info.UserKeyCount = ReadInt(line);
                continue;
            }

            var key = SectorKeyRegex().Match(line);
            if (key.Success && int.TryParse(key.Groups["sector"].Value, out var sector))
            {
                var value = key.Groups["key"].Value.ToUpperInvariant();
                var current = info.KnownKeys.TryGetValue(sector, out var pair) ? pair : (null, null);
                info.KnownKeys[sector] = key.Groups["type"].Value == "A"
                    ? (value, current.Item2)
                    : (current.Item1, value);
                continue;
            }

            if (line.StartsWith("Backdoor key.....", StringComparison.Ordinal))
            {
                var bd = BackdoorRegex().Match(line);
                if (bd.Success) info.BackdoorKey = bd.Groups["key"].Value.ToUpperInvariant();
                else if (line.Contains("detected but unknown", StringComparison.OrdinalIgnoreCase)) info.BackdoorUnknown = true;
                else if (line.Contains("same as key A/B", StringComparison.OrdinalIgnoreCase)) info.BackdoorSameAsKnownKey = true;
                continue;
            }

            if (line.StartsWith("Magic capabilities...", StringComparison.Ordinal) || (section == "magic" && info.Magic == MfcMagicKind.Unknown))
            {
                var value = line.StartsWith("Magic capabilities...", StringComparison.Ordinal)
                    ? line["Magic capabilities...".Length..].Trim()
                    : line;
                info.Magic = value switch
                {
                    var t when t.StartsWith("Gen 1a", StringComparison.OrdinalIgnoreCase) => MfcMagicKind.Gen1a,
                    var t when t.StartsWith("Gen 1b", StringComparison.OrdinalIgnoreCase) => MfcMagicKind.Gen1a,
                    var t when t.StartsWith("Gen 2", StringComparison.OrdinalIgnoreCase) => MfcMagicKind.Gen2,
                    var t when t.StartsWith("Gen 3", StringComparison.OrdinalIgnoreCase) => MfcMagicKind.Gen3,
                    var t when t.StartsWith("Gen 4", StringComparison.OrdinalIgnoreCase) => MfcMagicKind.Gen4,
                    var t when t.Contains("n/a", StringComparison.OrdinalIgnoreCase) => MfcMagicKind.None,
                    _ => info.Magic
                };
                continue;
            }

            if (line.StartsWith("Prng.......", StringComparison.Ordinal) || line.StartsWith("Prng........", StringComparison.Ordinal))
            {
                var value = line[(line.IndexOf('.') + 1)..].Trim(' ', '.');
                info.Prng = value.Contains("weak", StringComparison.OrdinalIgnoreCase) ? MfcPrngKind.Weak
                    : value.Contains("hard", StringComparison.OrdinalIgnoreCase) ? MfcPrngKind.Hard
                    : value.Contains("fail", StringComparison.OrdinalIgnoreCase) ? MfcPrngKind.Fail
                    : info.Prng;
                continue;
            }

            if (line.StartsWith("Static enc nonce...", StringComparison.Ordinal))
            {
                if (line.Contains("yes", StringComparison.OrdinalIgnoreCase)) info.Nonce = MfcNonceKind.StaticEncrypted;
                continue;
            }

            if (line.StartsWith("Static nonce...", StringComparison.Ordinal))
            {
                if (!line.Contains("yes", StringComparison.OrdinalIgnoreCase)) continue;
                info.Nonce = line.Contains("even when nested", StringComparison.OrdinalIgnoreCase)
                    ? MfcNonceKind.SuperStatic
                    : MfcNonceKind.Static;
                continue;
            }

            // 指纹节里第一行正式描述就是卡片型号；"n/a" 表示没识别出来。
            if (section == "fingerprint" && info.Fingerprint is null
                && !line.StartsWith("Block 0", StringComparison.Ordinal)
                && !line.Contains("Please report", StringComparison.Ordinal))
            {
                info.Fingerprint = line;
            }
        }

        return info;
    }

    private static string StripTag(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length > 3 && trimmed[0] == '[' && trimmed[2] == ']')
        {
            trimmed = trimmed[3..].Trim();
        }
        return trimmed;
    }

    private static int ReadInt(string line)
    {
        var digits = new string(line.SkipWhile(c => !char.IsDigit(c)).TakeWhile(char.IsDigit).ToArray());
        return int.TryParse(digits, out var value) ? value : 0;
    }

    [GeneratedRegex(@"^\s*UID:\s*(?<bytes>(?:[0-9A-Fa-f]{2}\s*)+)$")]
    private static partial Regex UidRegex();

    [GeneratedRegex(@"^ATQA:\s*(?<bytes>(?:[0-9A-Fa-f]{2}\s*)+)$")]
    private static partial Regex AtqaRegex();

    [GeneratedRegex(@"^SAK:\s*(?<sak>[0-9A-Fa-f]{2})\b")]
    private static partial Regex SakRegex();

    [GeneratedRegex(@"^Sector\s+(?<sector>\d+)\s+key\s+(?<type>[AB])\.\.\.\s+(?<key>[0-9A-Fa-f]{12})\b")]
    private static partial Regex SectorKeyRegex();

    [GeneratedRegex(@"(?<key>[0-9A-Fa-f]{12})\s*$")]
    private static partial Regex BackdoorRegex();
}
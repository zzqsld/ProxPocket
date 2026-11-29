using System.Text.RegularExpressions;
using ProxPocket.Core.Models;

namespace ProxPocket.Core.Services;

/// <summary>
/// 解析固件 v4.23346 已实现的 CPU 卡 / NFC 标签命令输出。
/// 只读取命令行打印出来的标签值，不做任何密码学推算。
/// </summary>
public static partial class AdvancedCardParser
{
    [GeneratedRegex(@"^(?<key>[A-Za-z][A-Za-z0-9 ()./&'\-]*?)\s*\.{2,}\s*(?<value>.*)$")]
    private static partial Regex DotValueRegex();

    [GeneratedRegex(@"^UID:\s*([0-9A-Fa-f ]+)$")]
    private static partial Regex MfuUidRegex();

    [GeneratedRegex(@"^\s*(\d+)/0x[0-9A-Fa-f]{2}\s*\|\s*((?:[0-9A-Fa-f]{2}\s*)+)\|")]
    private static partial Regex MfuBlockRegex();

    [GeneratedRegex(@"^\s*([0-9A-Fa-f]{2,4})\s*\|\s*((?:[0-9A-Fa-f]{2}\s*)+)$")]
    private static partial Regex FelicaBlockRegex();

    [GeneratedRegex(@"Balance\s*\((wallet|passbook)\):\s*(\d+)\s*\(0x([0-9A-Fa-f]+)\)", RegexOptions.IgnoreCase)]
    private static partial Regex FmcosBalanceRegex();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex DateRegex();

    public static MfuInfo ParseMfuInfo(string text)
    {
        string? type = null, uid = null, lockText = null, otp = null, version = null, size = null;
        string? signature = null, counter = null, ndefContainer = null, ndefMemory = null;

        foreach (var line in Lines(text))
        {
            if (line.StartsWith("TYPE:", StringComparison.OrdinalIgnoreCase))
            {
                type = Value(line, 5);
                continue;
            }

            var uidMatch = MfuUidRegex().Match(line);
            if (uidMatch.Success)
            {
                uid = HexUtil.Normalize(uidMatch.Groups[1].Value);
                continue;
            }

            if (line.StartsWith("Lock:", StringComparison.OrdinalIgnoreCase))
            {
                lockText = Value(line, 5);
            }
            else if (line.StartsWith("OTP:", StringComparison.OrdinalIgnoreCase))
            {
                otp = Value(line, 4);
            }
            else if (line.StartsWith("Raw bytes:", StringComparison.OrdinalIgnoreCase))
            {
                version = Value(line, 10);
            }
            else if (line.StartsWith("Size:", StringComparison.OrdinalIgnoreCase))
            {
                size = Value(line, 5);
            }
            else if (line.StartsWith("Signature verification:", StringComparison.OrdinalIgnoreCase))
            {
                signature = Value(line, 23);
            }
            else if (line.StartsWith("[02]:", StringComparison.OrdinalIgnoreCase))
            {
                counter = Value(line, 5);
            }
            else if (line.StartsWith("Capability Container:", StringComparison.OrdinalIgnoreCase))
            {
                ndefContainer = Value(line, 21);
            }
            else if (line.Contains("Memory Size:", StringComparison.OrdinalIgnoreCase) && ndefMemory is null)
            {
                var index = line.IndexOf("Memory Size:", StringComparison.OrdinalIgnoreCase);
                ndefMemory = line[(index + 12)..].Trim();
            }
        }

        return new MfuInfo(type, uid, lockText, otp, version, size, signature, counter, ndefContainer, ndefMemory);
    }

    public static IReadOnlyDictionary<int, string> ParseMfuBlocks(string text)
    {
        var blocks = new SortedDictionary<int, string>();
        foreach (var line in Lines(text))
        {
            var match = MfuBlockRegex().Match(line);
            if (!match.Success) continue;
            if (!int.TryParse(match.Groups[1].Value, out var block)) continue;
            blocks[block] = HexUtil.Normalize(match.Groups[2].Value);
        }
        return blocks;
    }

    public static FelicaInfo ParseFelicaInfo(string text)
    {
        string? idm = null, code = null, nfcId2 = null, mfgDate = null, pmm = null, icCode = null, mrt = null;
        var systems = new List<string>();

        foreach (var line in Lines(text))
        {
            var match = DotValueRegex().Match(line);
            if (!match.Success) continue;

            var key = match.Groups["key"].Value.Trim();
            var value = match.Groups["value"].Value.Trim();
            if (key.Equals("Primary IDm", StringComparison.OrdinalIgnoreCase))
            {
                idm = HexUtil.Normalize(value);
            }
            else if (key.Equals("Code", StringComparison.OrdinalIgnoreCase))
            {
                code = HexUtil.Normalize(HexPart(value));
            }
            else if (key.Equals("NFCID2", StringComparison.OrdinalIgnoreCase))
            {
                nfcId2 = HexUtil.Normalize(value);
            }
            else if (key.Equals("Mfg date", StringComparison.OrdinalIgnoreCase))
            {
                mfgDate = value;
            }
            else if (key.Equals("PMM", StringComparison.OrdinalIgnoreCase))
            {
                pmm = HexUtil.Normalize(value);
            }
            else if (key.Equals("IC code", StringComparison.OrdinalIgnoreCase))
            {
                icCode = value;
            }
            else if (key.Equals("MRT", StringComparison.OrdinalIgnoreCase))
            {
                mrt = HexUtil.Normalize(value);
            }
            else if (key.Equals("System Code", StringComparison.OrdinalIgnoreCase) && value.Length >= 4)
            {
                var system = value.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
                if (system.All(Uri.IsHexDigit) && !systems.Contains(system, StringComparer.OrdinalIgnoreCase))
                {
                    systems.Add(system.ToUpperInvariant());
                }
            }
        }

        return new FelicaInfo(idm, code, nfcId2, mfgDate, pmm, icCode, mrt, systems);
    }

    public static IReadOnlyDictionary<int, string> ParseFelicaBlocks(string text)
    {
        var blocks = new SortedDictionary<int, string>();
        foreach (var line in Lines(text))
        {
            var match = FelicaBlockRegex().Match(line);
            if (!match.Success) continue;
            if (!int.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.HexNumber, null, out var block)) continue;
            blocks[block] = HexUtil.Normalize(match.Groups[2].Value);
        }
        return blocks;
    }

    public static EmrtdInfo ParseEmrtdInfo(string text)
    {
        string? documentType = null, formFactor = null, issuing = null, nationality = null, name = null;
        string? number = null, dob = null, sex = null, expiry = null, optional = null;
        string? communication = null, authentication = null, pace = null, authResult = null, session = null;
        var warnings = new List<string>();

        foreach (var line in Lines(text))
        {
            if (line.Contains("check digit is invalid", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("Failed to read", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("Authentication failed", StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add(line);
            }

            var match = DotValueRegex().Match(line);
            if (!match.Success) continue;

            var key = match.Groups["key"].Value.Trim();
            var value = match.Groups["value"].Value.Trim();
            switch (key.ToLowerInvariant())
            {
                case "document type":
                    documentType = value;
                    break;
                case "document form factor":
                    formFactor = value;
                    break;
                case "issuing state":
                    issuing = value;
                    break;
                case "nationality":
                    nationality = value;
                    break;
                case "legal name":
                case "legal name (localized)":
                    name = value;
                    break;
                case "document number":
                    number = value;
                    break;
                case "date of birth":
                    dob = value;
                    break;
                case "legal sex marker":
                    sex = value;
                    break;
                case "date of expiry":
                    expiry = value;
                    break;
                case "optional elements":
                    optional = value;
                    break;
                case "communication standard":
                    communication = value;
                    break;
                case "authentication":
                    authentication = value;
                    break;
                case "pace":
                    pace = value;
                    break;
                case "authentication result":
                    authResult = value;
                    if (value.Contains("Failed", StringComparison.OrdinalIgnoreCase))
                    {
                        warnings.Add("Authentication result: Failed");
                    }
                    break;
                case "session":
                    session = value;
                    break;
            }
        }

        return new EmrtdInfo(documentType, formFactor, issuing, nationality, name, number, dob, sex, expiry,
            optional, communication, authentication, pace, authResult, session, warnings.Distinct().ToList());
    }

    public static SeosInfo ParseSeosInfo(string text)
    {
        string? selectedAdf = null, encryption = null, mac = null, staticResponse = null;
        string? randomIcc = null, diversifier = null, tag = null, value = null, responseCode = null;
        var errors = new List<string>();

        string[] errorMarkers =
        [
            "MAC Verification Failed",
            "Likely wrong",
            "Get Data Failed",
            "Selecting SEOS applet aid",
            "Selecting ADF file failed",
            "No PACS data found",
            "Mutual Auth Request Failed",
            "ADF OID tag not found"
        ];

        foreach (var line in Lines(text))
        {
            if (errorMarkers.Any(marker => line.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add(line);
            }

            var match = DotValueRegex().Match(line);
            if (!match.Success) continue;

            var key = match.Groups["key"].Value.Trim();
            var data = match.Groups["value"].Value.Trim();
            switch (key.ToLowerInvariant())
            {
                case "selected adf":
                    selectedAdf = data;
                    break;
                case "algoidcipher (encryption)":
                    encryption = data;
                    break;
                case "algoidhash (mac)":
                    mac = data;
                    break;
                case "static response detected":
                    staticResponse = data;
                    break;
                case "rnd.icc":
                    randomIcc = data;
                    break;
                case "diversifier":
                    diversifier = data;
                    break;
                case "tag":
                    tag = data;
                    break;
                case "value":
                    value = data;
                    break;
                case "response code":
                    responseCode = data;
                    break;
            }
        }

        return new SeosInfo(selectedAdf, encryption, mac, staticResponse, randomIcc, diversifier, tag, value,
            responseCode, errors.Distinct().ToList());
    }

    public static IReadOnlyList<FmcosBalance> ParseFmcosBalances(string text)
    {
        var balances = new List<FmcosBalance>();
        foreach (var line in Lines(text))
        {
            var match = FmcosBalanceRegex().Match(line);
            if (!match.Success) continue;
            if (!long.TryParse(match.Groups[2].Value, out var amount)) continue;
            balances.Add(new FmcosBalance(match.Groups[1].Value.ToLowerInvariant(), amount, match.Groups[3].Value.ToUpperInvariant()));
        }
        return balances;
    }

    public static FmcosInfo ParseFmcosInfo(string text)
    {
        bool selected = false;
        string? sw = null, dfName = null, issuerId = null, sfi = null, fci = null;

        foreach (var line in Lines(text))
        {
            if (line.Contains("SELECT MF (3F00) OK", StringComparison.OrdinalIgnoreCase))
            {
                selected = true;
                continue;
            }

            if (line.StartsWith("SW:", StringComparison.OrdinalIgnoreCase))
            {
                sw = Value(line, 3);
                continue;
            }

            if (line.StartsWith("FCI:", StringComparison.OrdinalIgnoreCase))
            {
                fci = Value(line, 4);
                continue;
            }

            var match = DotValueRegex().Match(line);
            if (match.Success)
            {
                var key = match.Groups["key"].Value.Trim();
                var value = match.Groups["value"].Value.Trim();
                if (key.Equals("DF Name (84)", StringComparison.OrdinalIgnoreCase))
                {
                    dfName = value;
                }
                else if (key.Equals("Issuer ID (9F0C)", StringComparison.OrdinalIgnoreCase))
                {
                    issuerId = value;
                }
                else if (key.Equals("SFI (88)", StringComparison.OrdinalIgnoreCase))
                {
                    sfi = value;
                }
                continue;
            }

            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var label = line[..colon].Trim();
            var rawValue = line[(colon + 1)..].Trim();
            if (label.Equals("DF Name (84)", StringComparison.OrdinalIgnoreCase))
            {
                dfName = rawValue;
            }
            else if (label.Equals("Issuer ID (9F0C)", StringComparison.OrdinalIgnoreCase))
            {
                issuerId = rawValue;
            }
            else if (label.Equals("SFI (88)", StringComparison.OrdinalIgnoreCase))
            {
                sfi = rawValue;
            }
        }

        return new FmcosInfo(selected, sw, dfName, issuerId, sfi, fci);
    }

    public static IReadOnlyList<FmcosHistoryRow> ParseFmcosHistory(string text)
    {
        var rows = new List<FmcosHistoryRow>();
        foreach (var line in Lines(text))
        {
            var parts = line.Split('|');
            if (parts.Length != 8) continue;
            var cells = parts.Select(p => p.Trim()).ToArray();
            if (!int.TryParse(cells[0], out var record)) continue;
            if (!DateRegex().IsMatch(cells[1])) continue;
            if (!cells[2].Contains(':')) continue;
            rows.Add(new FmcosHistoryRow(record, cells[1], cells[2], cells[3], cells[4], cells[5], cells[6], cells[7]));
        }
        return rows;
    }

    private static IEnumerable<string> Lines(string text)
    {
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;

            if (line.StartsWith("[usb]", StringComparison.OrdinalIgnoreCase))
            {
                var arrow = line.IndexOf("-->", StringComparison.Ordinal);
                if (arrow >= 0) line = line[(arrow + 3)..].Trim();
            }

            foreach (var tag in new[] { "[+]", "[=]", "[-]", "[!]", "[?]" })
            {
                if (!line.StartsWith(tag, StringComparison.Ordinal)) continue;
                line = line[tag.Length..].TrimStart();
                break;
            }

            if (line.Length > 0) yield return line;
        }
    }

    private static string Value(string line, int prefixLength) =>
        line.Length <= prefixLength ? "" : line[prefixLength..].Trim();

    /// <summary>取括号前的十六进制部分：FeliCa 的 Code 行是 "00 01 ( Sony )"。</summary>
    private static string HexPart(string value)
    {
        var index = value.IndexOf('(');
        return (index >= 0 ? value[..index] : value).Trim();
    }
}
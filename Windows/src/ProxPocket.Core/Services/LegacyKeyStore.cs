using ProxPocket.Core.Models;

namespace ProxPocket.Core.Services;

public sealed record LegacyCardKeys(
    string Uid,
    string SourceFile,
    IReadOnlyDictionary<int, (string? KeyA, string? KeyB, string AccessBits)> SectorKeys,
    IReadOnlyList<string> CandidateKeys);

public sealed record LegacyImportReport(
    IReadOnlyList<LegacyCardKeys> Cards,
    IReadOnlyList<string> CandidateKeys,
    IReadOnlyList<string> ScannedFiles,
    IReadOnlyList<string> MissingRoots)
{
    public string Summary =>
        $"{Cards.Count} 张按 UID 记录的卡、{CandidateKeys.Count} 个候选密钥（扫描 {ScannedFiles.Count} 个文件）";
}

/// <summary>
/// 读取机器上已有客户端（RDV4GUI / 20260415MAX / 官方客户端输出）留下的密钥文件。
/// 只解析数据格式，不调用也不复制它们的任何算法。
/// </summary>
public static class LegacyKeyStore
{
    public static IReadOnlyList<string> DefaultRoots { get; } =
    [
        @"D:\RDV4GUI260105\User",
        @"D:\RDV4GUI260105\Client",
        @"D:\20260415MAX\user\key",
        @"D:\20260415MAX\user",
        @"D:\20260415MAX\client",
    ];

    public static LegacyImportReport Scan(IReadOnlyList<string>? roots = null)
    {
        roots ??= DefaultRoots;
        var scanned = new List<string>();
        var missing = new List<string>();
        var cards = new Dictionary<string, Dictionary<int, (string? KeyA, string? KeyB, string AccessBits)>>(StringComparer.OrdinalIgnoreCase);
        var candidates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in roots)
        {
            if (!Directory.Exists(root))
            {
                missing.Add(root);
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(root))
            {
                try
                {
                    if (TryReadJsonCard(file, out var uid, out var sectorKeys, out var keys))
                    {
                        Merge(uid!, sectorKeys!, file, keys!);
                        scanned.Add(file);
                    }
                    else if (TryReadDic(file, out uid, out keys))
                    {
                        if (uid is null)
                        {
                            foreach (var key in keys!)
                            {
                                candidates[key] = key;
                            }
                        }
                        else
                        {
                            Merge(uid, null, file, keys!);
                        }
                        scanned.Add(file);
                    }
                }
                catch
                {
                    // 别人的目录里什么都有，读不动就跳过。
                }
            }
        }

        return new LegacyImportReport(
            cards.Keys.Order(StringComparer.OrdinalIgnoreCase)
                .Select(k => new LegacyCardKeys(k, sources[k], cards[k], []))
                .ToList(),
            candidates.Keys.Order(StringComparer.OrdinalIgnoreCase).ToList(),
            scanned,
            missing);

        void Merge(
            string cardUid,
            Dictionary<int, (string? KeyA, string? KeyB, string AccessBits)>? sectorKeys,
            string file,
            IReadOnlyList<string>? keys)
        {
            if (cardUid.Length is not (8 or 14) || !cardUid.All(Uri.IsHexDigit))
            {
                return;
            }

            if (sectorKeys is not null)
            {
                if (!cards.TryGetValue(cardUid, out var existing) || existing.Count < sectorKeys.Count)
                {
                    cards[cardUid] = new Dictionary<int, (string? KeyA, string? KeyB, string AccessBits)>(sectorKeys);
                }
            }
            else if (!cards.ContainsKey(cardUid))
            {
                cards[cardUid] = [];
            }

            foreach (var key in keys ?? [])
            {
                candidates[key] = key;
            }

            sources[cardUid] = file;
        }
    }

    private static bool TryReadJsonCard(
        string file,
        out string? uid,
        out Dictionary<int, (string? KeyA, string? KeyB, string AccessBits)>? sectorKeys,
        out List<string>? keys)
    {
        uid = null;
        sectorKeys = null;
        keys = null;

        if (!Path.GetExtension(file).Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var dump = DumpService.Load(file, "MIFARE");
        if (dump.Uid is null || dump.SectorKeys.Count == 0)
        {
            return false;
        }

        uid = dump.Uid;
        sectorKeys = new Dictionary<int, (string? KeyA, string? KeyB, string AccessBits)>(dump.SectorKeys);
        keys = Flatten(sectorKeys);
        return true;
    }

    private static bool TryReadDic(string file, out string? uid, out List<string>? keys)
    {
        uid = null;
        keys = null;

        if (!Path.GetExtension(file).Equals(".dic", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var stem = Path.GetFileNameWithoutExtension(file);
        var parsed = File.ReadLines(file)
            .Select(line => line.Trim().TrimEnd(','))
            .Where(line => line.All(Uri.IsHexDigit) && line.Length == 12)
            .Select(line => line.ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (parsed.Count == 0)
        {
            return false;
        }

        keys = parsed;
        if (stem.Length == 8 && stem.All(Uri.IsHexDigit))
        {
            uid = stem.ToUpperInvariant();
        }

        return true;
    }

    private static List<string> Flatten(Dictionary<int, (string? KeyA, string? KeyB, string AccessBits)> sectorKeys)
        => sectorKeys.Values
            .SelectMany(v => new[] { v.KeyA, v.KeyB })
            .Where(k => !string.IsNullOrWhiteSpace(k) && k!.Length == 12 && k.All(Uri.IsHexDigit))
            .Select(k => k!.ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}

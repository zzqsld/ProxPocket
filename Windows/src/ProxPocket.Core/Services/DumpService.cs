using System.Globalization;
using System.Text;
using System.Text.Json;
using ProxPocket.Core.Models;

namespace ProxPocket.Core.Services;

public static class DumpService
{
    public static CardDumpData Load(string path, string? protocolHint = null)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (IsKeyBin(path))
        {
            return LoadKeyBin(path);
        }

        return ext switch
        {
            ".bin" => LoadBin(path, protocolHint),
            ".eml" => LoadEml(path, protocolHint),
            ".json" => LoadJson(path, protocolHint),
            ".dump" => LoadBin(path, protocolHint),
            _ => LoadBin(path, protocolHint)
        };
    }

    /// <summary>proxmark3 的 &lt;uid&gt;-key.bin：前一半是每扇区 KeyA，后一半是 KeyB，各 6 字节。</summary>
    public static bool IsKeyBin(string path)
    {
        if (!Path.GetExtension(path).Equals(".bin", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (Path.GetFileNameWithoutExtension(path).EndsWith("-key", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            var length = new FileInfo(path).Length;
            return length is > 0 and < 1024 && length % 12 == 0;
        }
        catch
        {
            return false;
        }
    }

    public static CardDumpData LoadKeyBin(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var dump = new CardDumpData
        {
            Protocol = "MIFARE 密钥文件",
            SourcePath = path
        };

        var perSide = bytes.Length / 2;
        var sectors = perSide / 6;
        for (var i = 0; i < sectors; i++)
        {
            var keyA = HexUtil.ToHex(bytes[(i * 6)..(i * 6 + 6)]);
            var keyB = HexUtil.ToHex(bytes[(perSide + i * 6)..(perSide + i * 6 + 6)]);
            dump.SectorKeys[i] = (keyA, keyB, "");
        }

        var stem = Path.GetFileNameWithoutExtension(path);
        var marker = stem.LastIndexOf("mf-", StringComparison.OrdinalIgnoreCase) switch
        {
            >= 0 => stem[(stem.LastIndexOf("mf-", StringComparison.OrdinalIgnoreCase) + 3)..],
            _ => stem
        };
        var uidCandidate = marker.Replace("-key", string.Empty, StringComparison.OrdinalIgnoreCase);
        if (IsHex(uidCandidate) && uidCandidate.Length is 8 or 14)
        {
            dump.Uid = uidCandidate.ToUpperInvariant();
        }

        return dump;
    }

    public static void SaveMifareBin(string path, CardDumpData dump)
    {
        using var fs = File.Create(path);
        foreach (var block in dump.Blocks)
        {
            fs.Write(block);
        }
    }

    public static void SaveKeyBin(string path, CardDumpData dump)
    {
        var sectors = OrderedSectorKeys(dump);
        using var fs = File.Create(path);
        foreach (var (_, keys) in sectors)
        {
            fs.Write(HexUtil.ToBytes(PadKey(keys.KeyA)));
        }
        foreach (var (_, keys) in sectors)
        {
            fs.Write(HexUtil.ToBytes(PadKey(keys.KeyB)));
        }
    }

    /// <summary>写成官方 mfc v2 结构，密钥和控制位都能原样回来，也能被 proxmark3 自己读。</summary>
    public static void SaveMifareJson(string path, CardDumpData dump)
    {
        var sectors = OrderedSectorKeys(dump);
        var payload = new Dictionary<string, object?>
        {
            ["Created"] = "ProxPocket",
            ["FileType"] = "mfc v2",
            ["Card"] = new Dictionary<string, object?>
            {
                ["UID"] = dump.Uid ?? "",
                ["ATQA"] = dump.Atqa ?? "",
                ["SAK"] = dump.Sak ?? ""
            },
            ["blocks"] = dump.Blocks
                .Select((b, i) => (i, b))
                .ToDictionary(x => x.i.ToString(CultureInfo.InvariantCulture), x => HexUtil.ToHex(x.b)),
            ["SectorKeys"] = sectors
                .ToDictionary(
                    x => x.sector.ToString(CultureInfo.InvariantCulture),
                    x => (object)new Dictionary<string, object?>
                    {
                        ["KeyA"] = x.keys.KeyA ?? "",
                        ["KeyB"] = x.keys.KeyB ?? "",
                        ["AccessConditions"] = x.keys.AccessBits ?? "",
                        ["AccessConditionsText"] = new Dictionary<string, string>()
                    })
        };

        File.WriteAllText(path, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
    }

    private static IEnumerable<(int sector, (string? KeyA, string? KeyB, string AccessBits) keys)> OrderedSectorKeys(CardDumpData dump)
        => dump.SectorKeys.OrderBy(kv => kv.Key).Select(kv => (kv.Key, kv.Value));

    private static string PadKey(string? key)
    {
        var hex = HexUtil.Normalize(key);
        return hex.Length == 12 ? hex : "FFFFFFFFFFFF";
    }

    private static bool IsHex(string value) => value.Length > 0 && value.All(Uri.IsHexDigit);

    /// <summary>一堆输出文件里挑最能代表“卡数据 + 密钥”的那个：优先 -dump.json，跳过 -key.bin。</summary>
    public static string? PickDumpFile(IEnumerable<string> files, string? uid = null)
    {
        return files
            .Where(f => File.Exists(f) && !IsKeyBin(f))
            .Select(f => (Path: f, Score: DumpScore(f, uid)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => File.GetLastWriteTimeUtc(x.Path))
            .Select(x => x.Path)
            .FirstOrDefault();
    }

    private static int DumpScore(string file, string? uid)
    {
        var name = Path.GetFileName(file).ToLowerInvariant();
        var ext = Path.GetExtension(name);
        var score = ext switch
        {
            ".json" => 30,
            ".bin" => 20,
            ".dump" => 18,
            ".eml" => 15,
            ".asc" => 10,
            _ => 0
        };

        if (score == 0)
        {
            return 0;
        }

        if (name.Contains("-dump", StringComparison.Ordinal))
        {
            score += 40;
        }

        if (!string.IsNullOrWhiteSpace(uid) && name.Contains(uid.ToLowerInvariant(), StringComparison.Ordinal))
        {
            score += 100;
        }

        return score;
    }

    public static void SaveTextExport(string path, CardDumpData dump)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"FileType,Export v1");
        sb.AppendLine($"Protocol,{dump.Protocol}");
        sb.AppendLine($"UID,{dump.Uid}");
        sb.AppendLine($"BlockSize,{dump.BlockSize}");
        for (var i = 0; i < dump.Blocks.Count; i++)
        {
            sb.AppendLine($"{i:D3},{HexUtil.ToHex(dump.Blocks[i])}");
        }
        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    private static CardDumpData LoadBin(string path, string? protocolHint)
    {
        var bytes = File.ReadAllBytes(path);
        var blockSize = (protocolHint ?? "").Contains("15", StringComparison.Ordinal) ? 4 : 16;
        if (bytes.Length % 4 == 0 && bytes.Length % 16 != 0)
        {
            blockSize = 4;
        }
        else if (bytes.Length % 16 == 0)
        {
            blockSize = 16;
        }

        var dump = new CardDumpData
        {
            Protocol = protocolHint ?? (blockSize == 4 ? "ISO15693/Ultralight" : "MIFARE"),
            BlockSize = blockSize,
            SourcePath = path
        };

        for (var i = 0; i + blockSize <= bytes.Length; i += blockSize)
        {
            var block = bytes[i..(i + blockSize)];
            dump.Blocks.Add(block);
        }

        ApplyMifareMetadata(dump);
        return dump;
    }

    /// <summary>从 trailer 块反推 UID/ATQA/SAK 和每扇区密钥，.bin 和 .eml 共用。</summary>
    private static void ApplyMifareMetadata(CardDumpData dump)
    {
        if (!dump.Protocol.Contains("MIFARE", StringComparison.OrdinalIgnoreCase) || dump.BlockSize != 16 || dump.Blocks.Count == 0)
        {
            return;
        }

        var block0 = dump.Blocks[0];
        dump.Uid = HexUtil.ToHex(block0[..Math.Min(4, block0.Length)]);
        if (block0.Length >= 6) dump.Sak = HexUtil.ToHex(block0[5..6]);
        if (block0.Length >= 8) dump.Atqa = HexUtil.ToHex(block0[6..8]);

        for (var i = 3; i < dump.Blocks.Count; i += 4)
        {
            var trailer = dump.Blocks[i];
            if (trailer.Length < 16) continue;
            dump.SectorKeys[i / 4] = (
                HexUtil.ToHex(trailer[..6]),
                HexUtil.ToHex(trailer[10..16]),
                HexUtil.ToHex(trailer[6..10]));
        }
    }

    private static CardDumpData LoadEml(string path, string? protocolHint)
    {
        var dump = new CardDumpData
        {
            Protocol = protocolHint ?? "MIFARE",
            BlockSize = 16,
            SourcePath = path
        };

        foreach (var rawLine in File.ReadLines(path))
        {
            var hex = HexUtil.Normalize(rawLine);
            if (hex.Length == 0) continue;
            var block = HexUtil.ToBytes(hex);
            if (dump.BlockSize == 16 && block.Length == 4)
            {
                dump.Protocol = protocolHint ?? "ISO15693/Ultralight";
                SetBlockSize(dump, 4);
            }
            dump.Blocks.Add(Pad(block, dump.BlockSize));
        }

        ApplyMifareMetadata(dump);

        return dump;
    }

    private static CardDumpData LoadJson(string path, string? protocolHint)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        var dump = new CardDumpData
        {
            SourcePath = path,
            Protocol = root.TryGetProperty("FileType", out var ft) ? ft.GetString() ?? protocolHint ?? "MIFARE" : protocolHint ?? "MIFARE"
        };

        var metadata = new Dictionary<string, string>();
        if (root.TryGetProperty("Created", out var created))
        {
            metadata["Created"] = created.GetString() ?? "";
        }

        if (root.TryGetProperty("Card", out var card) && card.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in card.EnumerateObject())
            {
                var text = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() ?? "" : prop.Value.ToString();
                metadata[prop.Name] = text;
            }

            dump.Uid = GetHex(card, "uid", "UID");
            dump.Atqa = GetHex(card, "atqa", "ATQA");
            dump.Sak = GetHex(card, "sak", "SAK");
            var bs = GetHex(card, "bytesperpage", "BlockSize");
            if (bs.Length >= 2 && int.TryParse(bs, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed))
            {
                dump.Protocol = protocolHint ?? "ISO15693/Ultralight";
                SetBlockSize(dump, parsed);
            }
        }

        if (root.TryGetProperty("SectorKeys", out var keys) && keys.ValueKind == JsonValueKind.Object)
        {
            foreach (var sectorProp in keys.EnumerateObject())
            {
                if (!int.TryParse(sectorProp.Name, out var sector) || sectorProp.Value.ValueKind != JsonValueKind.Object) continue;
                var keyA = GetHex(sectorProp.Value, "KeyA");
                var keyB = GetHex(sectorProp.Value, "KeyB");
                var ac = GetHex(sectorProp.Value, "AccessConditions");
                dump.SectorKeys[sector] = (keyA, keyB, ac);
            }
        }

        if (root.TryGetProperty("blocks", out var blocks) && blocks.ValueKind == JsonValueKind.Object)
        {
            var ordered = blocks.EnumerateObject()
                .Where(p => int.TryParse(p.Name, out _))
                .OrderBy(p => int.Parse(p.Name, CultureInfo.InvariantCulture))
                .ToList();
            var hexes = ordered.Select(p => BlockHex(p.Value)).ToList();

            if (dump.BlockSize == 16 && hexes.Any(h => h.Length == 8))
            {
                SetBlockSize(dump, 4);
            }

            foreach (var hex in hexes)
            {
                if (hex.Length == 0) continue;
                dump.Blocks.Add(Pad(HexUtil.ToBytes(hex), dump.BlockSize));
            }
        }
        else if (root.TryGetProperty("raw", out var raw) && raw.ValueKind == JsonValueKind.String)
        {
            var bytes = HexUtil.ToBytes(raw.GetString());
            SetBlockSize(dump, 4);
            for (var i = 0; i + dump.BlockSize <= bytes.Length; i += dump.BlockSize)
            {
                dump.Blocks.Add(bytes[i..(i + dump.BlockSize)]);
            }
        }

        dump.Metadata = metadata;
        return dump;
    }

    private static void SetBlockSize(CardDumpData dump, int blockSize)
    {
        if (blockSize <= 0) return;
        for (var i = 0; i < dump.Blocks.Count; i++)
        {
            dump.Blocks[i] = Pad(dump.Blocks[i], blockSize);
        }
        dump.BlockSize = blockSize;
    }

    private static byte[] Pad(byte[] block, int blockSize)
    {
        if (block.Length == blockSize) return block;
        var padded = new byte[blockSize];
        Array.Copy(block, padded, Math.Min(block.Length, blockSize));
        return padded;
    }

    private static string GetHex(JsonElement el, params string[] names)
    {
        foreach (var name in names)
        {
            foreach (var prop in el.EnumerateObject())
            {
                if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
                {
                    return HexUtil.Normalize(prop.Value.GetString());
                }
            }
        }
        return "";
    }

    /// <summary>mfc v2 的 blocks 值是十六进制字符串；个别版本写成 `{ "data": "..." }` 对象。</summary>
    private static string BlockHex(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.String => HexUtil.Normalize(el.GetString()),
        JsonValueKind.Object => GetHex(el, "data", "Data"),
        _ => ""
    };
}

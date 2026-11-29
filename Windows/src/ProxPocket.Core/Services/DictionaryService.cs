using System.Text;
using System.Text.Json;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;

namespace ProxPocket.Core.Services;

public sealed class DictionaryService
{
    private static readonly string[] KnownKinds =
    [
        "MIFARE", "Ultralight", "T55xx", "IClass", "DESFire", "Plus"
    ];

    public static string UserDataDirectory()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ProxPocket");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string LocalVaultPath() => Path.Combine(UserDataDirectory(), "local_keys.json");

    public static string SettingsPath() => Path.Combine(UserDataDirectory(), "settings.json");

    public static IEnumerable<DictionaryFile> EnumerateClientDictionaries(string clientPath)
    {
        if (string.IsNullOrWhiteSpace(clientPath)) yield break;
        var root = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(clientPath)) ?? "", "dictionaries");
        if (!Directory.Exists(root)) yield break;

        foreach (var file in Directory.EnumerateFiles(root, "*.dic", SearchOption.AllDirectories).OrderBy(f => f))
        {
            DictionaryFile Value()
            {
                var name = Path.GetFileName(file);
                var lines = File.ReadAllLines(file);
                var count = lines.Count(l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith("#", StringComparison.Ordinal));
                return new DictionaryFile(name, file, KindFor(name), new FileInfo(file).Length, count);
            }
            yield return Value();
        }
    }

    public static List<string> ReadKeys(string path)
    {
        if (!File.Exists(path)) return [];
        return File.ReadLines(path)
            .Select(k => HexUtil.Normalize(k))
            .Where(k => k.Length is 6 or 8 or 12 or 16 or 32)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static void WriteKeys(string path, IEnumerable<string> keys)
    {
        var normalized = keys
            .Select(k => HexUtil.Normalize(k))
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".");
        File.WriteAllLines(path, normalized, new UTF8Encoding(false));
    }

    public static string DeduplicateAndSort(IEnumerable<string> keys)
    {
        var distinct = keys
            .Select(k => HexUtil.Normalize(k))
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k.Length)
            .ThenBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return string.Join(Environment.NewLine, distinct);
    }

    public static List<KeyRecord> LoadLocalVault()
    {
        var path = LocalVaultPath();
        if (!File.Exists(path)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<KeyRecord>>(File.ReadAllText(path), JsonOptions()) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static void SaveLocalVault(IEnumerable<KeyRecord> records)
    {
        var list = records
            .GroupBy(r => $"{r.Key}|{r.KeyType}|{r.Uid}|{r.Sector}|{r.Slot}")
            .Select(g => g.OrderByDescending(r => r.Time).First())
            .ToList();
        File.WriteAllText(LocalVaultPath(), JsonSerializer.Serialize(list, JsonOptions()), Encoding.UTF8);
    }

    /// <summary>按 UID 取本地密钥库里已知的每扇区 A/B 密钥。</summary>
    public static Dictionary<int, (string? KeyA, string? KeyB)> SectorKeysForUid(string uid)
    {
        var result = new Dictionary<int, (string? KeyA, string? KeyB)>();
        if (string.IsNullOrWhiteSpace(uid))
        {
            return result;
        }

        foreach (var record in LoadLocalVault().Where(r => !string.IsNullOrWhiteSpace(r.Uid)
                     && string.Equals(r.Uid, uid, StringComparison.OrdinalIgnoreCase)
                     && r.Sector >= 0
                     && r.Key.Length == 12))
        {
            var sector = record.Sector!.Value;
            result.TryGetValue(sector, out var current);
            result[sector] = record.Slot.Equals("B", StringComparison.OrdinalIgnoreCase)
                ? (current.Item1, record.Key)
                : (record.Key, current.Item2);
        }

        return result;
    }

    public static Pm3Settings? LoadSettings()
    {
        var path = SettingsPath();
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<Pm3Settings>(File.ReadAllText(path), JsonOptions());
        }
        catch
        {
            return null;
        }
    }

    public static void SaveSettings(Pm3Settings settings)
    {
        File.WriteAllText(SettingsPath(), JsonSerializer.Serialize(settings, JsonOptions()), Encoding.UTF8);
    }

    private static string KindFor(string name)
    {
        var lower = name.ToLowerInvariant();
        if (lower.Contains("mfu") || lower.Contains("ultr") || lower.Contains("ntag")) return "Ultralight";
        if (lower.Contains("t55")) return "T55xx";
        if (lower.Contains("iclass")) return "IClass";
        if (lower.Contains("des") || lower.Contains("mfdes")) return "DESFire";
        if (lower.Contains("mfp") || lower.Contains("plus")) return "Plus";
        if (lower.Contains("mfc") || lower.Contains("mf") || lower.Contains("key")) return "MIFARE";
        return KnownKinds.FirstOrDefault(Known => lower.Contains(Known.ToLowerInvariant())) ?? "Other";
    }

    private static JsonSerializerOptions JsonOptions() => new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };
}

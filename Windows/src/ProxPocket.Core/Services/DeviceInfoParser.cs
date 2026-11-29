using System.Text.RegularExpressions;
using ProxPocket.Core.Models;

namespace ProxPocket.Core.Services;

public static partial class DeviceInfoParser
{
    public static DeviceInfo ParseClientVersion(string output)
    {
        var tag = FirstMatch(ClientTagRegex(), output);
        return new DeviceInfo(
            ClientVersion: tag ?? "unknown",
            FirmwareTag: null,
            Platform: null,
            Bootloader: null,
            HwModel: null,
            Fpga: null,
            CapabilitiesVersion: null,
            CapabilitiesMatched: null,
            EmulatorMemoryBytes: null,
            RawFields: Empty());
    }

    public static DeviceInfo ParseHwVersion(string output, string clientVersion)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in FieldRegex().Matches(output))
        {
            var name = m.Groups["name"].Value.Trim();
            var value = m.Groups["value"].Value.Trim();
            if (name.Length > 0 && value.Length > 0 && !fields.ContainsKey(name))
            {
                fields[name] = value;
            }
        }

        string? Value(params string[] names)
        {
            foreach (var name in names)
            {
                foreach (var kv in fields)
                {
                    if (kv.Key.Equals(name, StringComparison.OrdinalIgnoreCase)) return kv.Value;
                }
                foreach (var kv in fields)
                {
                    if (kv.Key.Contains(name, StringComparison.OrdinalIgnoreCase)) return kv.Value;
                }
            }
            return null;
        }

        var capsMismatch = FirstMatch(CapsMismatchRegex(), output);
        var caps = capsMismatch is null ? null : FirstMatch(CapsDeviceRegex(), output);
        var emu = FirstMatch(EmulatorRegex(), output);
        var firmwareTag = FirstMatch(FirmwareTagRegex(), output) ?? FirstMatch(ClientTagRegex(), output);

        var bootrom = Value("Bootrom");
        var uc = Value("uC", "Embedded Processor");
        var model = Value("Firmware", "Model");
        var isMax = output.Contains("proxmark3-max", StringComparison.OrdinalIgnoreCase)
                    || output.Contains("PM3Max", StringComparison.OrdinalIgnoreCase)
                    || output.Contains("PM3PMAX", StringComparison.OrdinalIgnoreCase);

        var platform = isMax
            ? $"PM3Max{(uc is null ? "" : " / " + uc)}"
            : model ?? uc ?? Value("Platform");

        return new DeviceInfo(
            ClientVersion: clientVersion,
            FirmwareTag: firmwareTag,
            Platform: platform,
            Bootloader: bootrom,
            HwModel: model ?? (isMax ? "PM3Max" : "Proxmark3"),
            Fpga: Value("FPGA firmware", "FPGA"),
            CapabilitiesVersion: int.TryParse(caps, out var capsVersion) ? capsVersion : null,
            CapabilitiesMatched: capsMismatch is null,
            EmulatorMemoryBytes: int.TryParse(emu, out var emuBytes) ? emuBytes : null,
            RawFields: fields);
    }

    private static IReadOnlyDictionary<string, string> Empty() => new Dictionary<string, string>();
    private static string? FirstMatch(Regex regex, string text) => regex.Match(text) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"(v\d+\.\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex ClientTagRegex();

    [GeneratedRegex(@"/(v\d+\.\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex FirmwareTagRegex();

    [GeneratedRegex(@"^\s*(?:--=\s*)?(?<name>[A-Za-z][A-Za-z0-9 /_-]*?)\s*(?:\.{2,}|:)\s*(?<value>.+?)\s*$",
        RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex FieldRegex();

    [GeneratedRegex(@"Capabilities structure version", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CapsMismatchRegex();

    [GeneratedRegex(@"\(v(\d+)\s*!=\s*v\d+\)", RegexOptions.CultureInvariant)]
    private static partial Regex CapsDeviceRegex();

    [GeneratedRegex(@"[Ee]mulator memory\D*(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex EmulatorRegex();
}

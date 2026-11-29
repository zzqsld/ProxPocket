namespace ProxPocket.Core.Models;

public sealed record DeviceInfo(
    string ClientVersion,
    string? FirmwareTag,
    string? Platform,
    string? Bootloader,
    string? HwModel,
    string? Fpga,
    int? CapabilitiesVersion,
    bool? CapabilitiesMatched,
    int? EmulatorMemoryBytes,
    IReadOnlyDictionary<string, string> RawFields)
{
    public bool IsPm3MaxFamily =>
        Platform?.Contains("PM3Max", StringComparison.OrdinalIgnoreCase) == true
        || HwModel?.Contains("PM3Max", StringComparison.OrdinalIgnoreCase) == true
        || Bootloader?.Contains("proxmark3-max", StringComparison.OrdinalIgnoreCase) == true;

    public string CapabilitiesText => CapabilitiesMatched switch
    {
        false => $"caps v{CapabilitiesVersion} 与客户端不匹配",
        true => "caps 与客户端匹配",
        _ => "caps 未知"
    };

    public bool SupportsV423346 => CapabilitiesMatched != false;

    public string Summary => $"{HwModel ?? "Proxmark3"} / {FirmwareTag ?? "固件版本未知"} / {Platform ?? "未知平台"} / {CapabilitiesText} / emu {EmulatorMemoryBytes?.ToString() ?? "?"}B";
}

using System.Text;
using System.Text.Json;
using ProxPocket.Core.Services;

namespace ProxPocket.Core.Models;

public sealed class KeyRecord
{
    public int Id { get; set; }
    public string Key { get; set; } = "";
    public string KeyType { get; set; } = "MFC";
    public string Note { get; set; } = "";
    public DateTime Time { get; set; } = DateTime.Now;
    public string Source { get; set; } = "manual";
    public string? Uid { get; set; }
    public int? Sector { get; set; }
    public string Slot { get; set; } = "";
    public string DisplayTime => Time.ToString("yyyy-MM-dd HH:mm");

    public string Scope => Uid is null
        ? "通用"
        : $"UID {Uid}{(Sector is null ? "" : $" 扇区 {Sector:D2}")}{(string.IsNullOrEmpty(Slot) ? "" : $" {Slot}")}";
}

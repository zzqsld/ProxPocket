namespace ProxPocket.Core.Models;

public sealed class CardDumpData
{
    public string Protocol { get; set; } = "MIFARE";
    public string? Uid { get; set; }
    public string? Atqa { get; set; }
    public string? Sak { get; set; }
    public string SourcePath { get; set; } = "";
    public int BlockSize { get; set; } = 16;
    public List<byte[]> Blocks { get; } = [];
    public Dictionary<int, (string? KeyA, string? KeyB, string AccessBits)> SectorKeys { get; } = [];
    public IReadOnlyDictionary<string, string> Metadata { get; set; } = new Dictionary<string, string>();
    public int BlockCount => Blocks.Count;
}

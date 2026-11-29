using ProxPocket.Core.Common;

namespace ProxPocket.Core.Models;

public sealed class BlockRow : ObservableObject
{
    private string _data = "";
    private string _lock = "";
    private string _note = "";
    private string _ascii = "";

    public int Index { get; init; }
    public string Label => Index.ToString("000");

    public string Data
    {
        get => _data;
        set => SetProperty(ref _data, value);
    }

    public string Lock
    {
        get => _lock;
        set => SetProperty(ref _lock, value);
    }

    public string Note
    {
        get => _note;
        set => SetProperty(ref _note, value);
    }

    public string Ascii
    {
        get => _ascii;
        set => SetProperty(ref _ascii, value);
    }
}

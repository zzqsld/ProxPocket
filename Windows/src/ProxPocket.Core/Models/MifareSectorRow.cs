using ProxPocket.Core.Common;

namespace ProxPocket.Core.Models;

public sealed class MifareSectorRow : ObservableObject
{
    private string _keyA = "";
    private string _keyB = "";
    private string _access = "";
    private string _status = "";
    private string _dataPreview = "";

    public int Sector { get; init; }
    public int TrailerBlock { get; init; }
    public string Label => Sector.ToString("00");

    public string KeyA
    {
        get => _keyA;
        set
        {
            if (SetProperty(ref _keyA, value))
            {
                OnPropertyChanged(nameof(KeyMask));
                OnPropertyChanged(nameof(Status));
            }
        }
    }

    public string KeyB
    {
        get => _keyB;
        set
        {
            if (SetProperty(ref _keyB, value))
            {
                OnPropertyChanged(nameof(KeyMask));
                OnPropertyChanged(nameof(Status));
            }
        }
    }

    public string Access
    {
        get => _access;
        set => SetProperty(ref _access, value);
    }

    public string DataPreview
    {
        get => _dataPreview;
        set => SetProperty(ref _dataPreview, value);
    }

    public string KeyMask => $"{Mask(KeyA)} / {Mask(KeyB)}";
    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public bool HasKey => IsKey(KeyA) || IsKey(KeyB);
    public string AccessText => Access;

    private static string Mask(string key) => IsKey(key) ? key : "------------";
    private static bool IsKey(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length == 12 && Uri.IsHexDigit(value[0]);
}

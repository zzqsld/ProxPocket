using System.IO;
using Microsoft.Win32;
using ProxPocket.Core.Services;

namespace ProxPocket.App.ViewModels;

public sealed class SeosViewModel : PageViewModelBase
{
    private string _aid = "";
    private string _privacyKey = "0";
    private string _authKey = "0";
    private string _gdfPrivacyKey = "3";
    private string _pacsOid = "";
    private string _keyFile = "";
    private string _selectedAdf = "";
    private string _encryption = "";
    private string _mac = "";
    private string _staticResponse = "";
    private string _randomIcc = "";
    private string _diversifier = "";
    private string _pacsTag = "";
    private string _pacsValue = "";
    private string _responseCode = "";
    private string _errors = "";
    private string _output = "";
    private string _status = "HID SEOS：只读 ADF / GDF / PACS 信息。卡片认证需要密钥，固件不会绕过。";

    public SeosViewModel(Pm3Service service) : base(service)
    {
        InfoCommand = new AsyncRelayCommand(() => Info());
        GdfCommand = new AsyncRelayCommand(() => Gdf());
        PacsCommand = new AsyncRelayCommand(() => Pacs());
        BrowseKeyFileCommand = new RelayCommand(_ => BrowseKeyFile());
        ClearKeyFileCommand = new RelayCommand(_ => KeyFile = "");
    }

    public override string Title => "HID SEOS";

    public string Aid { get => _aid; set => SetProperty(ref _aid, value); }
    public string PrivacyKey { get => _privacyKey; set => SetProperty(ref _privacyKey, value); }
    public string AuthKey { get => _authKey; set => SetProperty(ref _authKey, value); }
    public string GdfPrivacyKey { get => _gdfPrivacyKey; set => SetProperty(ref _gdfPrivacyKey, value); }
    public string PacsOid { get => _pacsOid; set => SetProperty(ref _pacsOid, value); }
    public string KeyFile { get => _keyFile; set => SetProperty(ref _keyFile, value); }
    public string SelectedAdf { get => _selectedAdf; set => SetProperty(ref _selectedAdf, value); }
    public string Encryption { get => _encryption; set => SetProperty(ref _encryption, value); }
    public string Mac { get => _mac; set => SetProperty(ref _mac, value); }
    public string StaticResponse { get => _staticResponse; set => SetProperty(ref _staticResponse, value); }
    public string RandomIcc { get => _randomIcc; set => SetProperty(ref _randomIcc, value); }
    public string Diversifier { get => _diversifier; set => SetProperty(ref _diversifier, value); }
    public string PacsTag { get => _pacsTag; set => SetProperty(ref _pacsTag, value); }
    public string PacsValue { get => _pacsValue; set => SetProperty(ref _pacsValue, value); }
    public string ResponseCode { get => _responseCode; set => SetProperty(ref _responseCode, value); }
    public string Errors { get => _errors; set => SetProperty(ref _errors, value); }
    public string Output { get => _output; set => SetProperty(ref _output, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }

    public AsyncRelayCommand InfoCommand { get; }
    public AsyncRelayCommand GdfCommand { get; }
    public AsyncRelayCommand PacsCommand { get; }
    public RelayCommand BrowseKeyFileCommand { get; }
    public RelayCommand ClearKeyFileCommand { get; }

    private async Task Info()
    {
        try
        {
            Status = "正在执行 hf seos info：选择 ADF、读取加密算法与静态响应…";
            var result = await Service.SeosInfoAsync(AidOrNull(), Slot(PrivacyKey, "Privacy Key"), Slot(AuthKey, "Auth Key"), KeyFileOrNull(), CancellationToken.None);
            Output = result.RawText;
            Apply(AdvancedCardParser.ParseSeosInfo(result.RawText));
            Status = string.IsNullOrWhiteSpace(SelectedAdf)
                ? "hf seos info 没有选中 ADF。没有对应密钥时，SEOS 卡大多只会返回失败。"
                : $"SEOS：已选中 ADF {SelectedAdf}。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task Gdf()
    {
        try
        {
            Status = "正在执行 hf seos gdf：读取全局目录文件…";
            var result = await Service.SeosGdfAsync(AidOrNull(), Slot(GdfPrivacyKey, "GDF Privacy Key"), KeyFileOrNull(), CancellationToken.None);
            Output = result.RawText;
            Apply(AdvancedCardParser.ParseSeosInfo(result.RawText));
            Status = result.LooksSuccessful ? "SEOS GDF 读取完成，原始内容见输出。" : "SEOS GDF 读取未完成，查看输出与错误。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task Pacs()
    {
        try
        {
            Status = "正在执行 hf seos pacs：读取 PACS 门禁数据对象…";
            var result = await Service.SeosPacsAsync(AidOrNull(), string.IsNullOrWhiteSpace(PacsOid) ? null : PacsOid,
                Slot(PrivacyKey, "Privacy Key"), Slot(AuthKey, "Auth Key"), KeyFileOrNull(), CancellationToken.None);
            Output = result.RawText;
            Apply(AdvancedCardParser.ParseSeosInfo(result.RawText));
            Status = string.IsNullOrWhiteSpace(PacsValue)
                ? "hf seos pacs 没有读到 PACS 值。多数门禁卡需要正确密钥，本页不提供密钥猜测。"
                : $"SEOS PACS：{PacsTag} = {PacsValue}";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private void BrowseKeyFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择 SEOS 密钥文件（managekeys --save 生成的 .bin）",
            Filter = "SEOS 密钥文件 (*.bin)|*.bin|所有文件 (*.*)|*.*",
            InitialDirectory = Service.OutputDirectory()
        };
        if (dialog.ShowDialog() == true)
        {
            KeyFile = dialog.FileName;
            Status = "已选择密钥文件；每次操作都会在同一个客户端进程里先加载再认证，密钥不会被打印。";
        }
    }

    private void Apply(ProxPocket.Core.Models.SeosInfo info)
    {
        SelectedAdf = info.SelectedAdf ?? "";
        Encryption = info.Encryption ?? "";
        Mac = info.Mac ?? "";
        StaticResponse = info.StaticResponse ?? "";
        RandomIcc = info.RandomIcc ?? "";
        Diversifier = info.Diversifier ?? "";
        PacsTag = info.PacsTag ?? "";
        PacsValue = info.PacsValue ?? "";
        ResponseCode = info.ResponseCode ?? "";
        Errors = info.Errors.Count == 0 ? "" : string.Join(Environment.NewLine, info.Errors);
    }

    private string? AidOrNull() => string.IsNullOrWhiteSpace(Aid) ? null : Aid;

    private string? KeyFileOrNull() => string.IsNullOrWhiteSpace(KeyFile) ? null : KeyFile;

    private static int? Slot(string text, string label)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!int.TryParse(text.Trim(), out var index) || index is < 0 or > 15)
        {
            throw new ArgumentException($"{label} 是 0–15 的十进制槽位号。");
        }
        return index;
    }
}
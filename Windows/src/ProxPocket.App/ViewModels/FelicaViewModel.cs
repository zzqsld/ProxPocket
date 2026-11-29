using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;

namespace ProxPocket.App.ViewModels;

public sealed class FelicaViewModel : PageViewModelBase
{
    private string _idm = "";
    private string _code = "";
    private string _nfcId2 = "";
    private string _mfgDate = "";
    private string _pmm = "";
    private string _icCode = "";
    private string _mrt = "";
    private string _systems = "";
    private string _serviceNumber = "01";
    private string _serviceCode = "8B00";
    private string _blockNumber = "01";
    private string _blockElement = "8000";
    private string _liteKey = "";
    private string _output = "";
    private string _status = "FeliCa：读卡信息、Dump、Lite Dump 都调用固件自带的 hf felica 命令。";

    public FelicaViewModel(Pm3Service service) : base(service)
    {
        ReadInfoCommand = new AsyncRelayCommand(() => ReadInfo());
        DumpCommand = new AsyncRelayCommand(() => Dump());
        LiteDumpCommand = new AsyncRelayCommand(() => LiteDump());
        ReadBlockCommand = new AsyncRelayCommand(() => ReadBlock());
        RefreshFilesCommand = new RelayCommand(_ => RefreshFiles());
    }

    public override string Title => "FeliCa";

    public string Idm { get => _idm; set => SetProperty(ref _idm, value); }
    public string Code { get => _code; set => SetProperty(ref _code, value); }
    public string NfcId2 { get => _nfcId2; set => SetProperty(ref _nfcId2, value); }
    public string MfgDate { get => _mfgDate; set => SetProperty(ref _mfgDate, value); }
    public string Pmm { get => _pmm; set => SetProperty(ref _pmm, value); }
    public string IcCode { get => _icCode; set => SetProperty(ref _icCode, value); }
    public string Mrt { get => _mrt; set => SetProperty(ref _mrt, value); }
    public string Systems { get => _systems; set => SetProperty(ref _systems, value); }
    public string ServiceNumber { get => _serviceNumber; set => SetProperty(ref _serviceNumber, value); }
    public string ServiceCode { get => _serviceCode; set => SetProperty(ref _serviceCode, value); }
    public string BlockNumber { get => _blockNumber; set => SetProperty(ref _blockNumber, value); }
    public string BlockElement { get => _blockElement; set => SetProperty(ref _blockElement, value); }
    public string LiteKey { get => _liteKey; set => SetProperty(ref _liteKey, value); }
    public string Output { get => _output; set => SetProperty(ref _output, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }

    public ObservableCollection<string> RecentFiles { get; } = [];

    public AsyncRelayCommand ReadInfoCommand { get; }
    public AsyncRelayCommand DumpCommand { get; }
    public AsyncRelayCommand LiteDumpCommand { get; }
    public AsyncRelayCommand ReadBlockCommand { get; }
    public RelayCommand RefreshFilesCommand { get; }

    private async Task ReadInfo()
    {
        try
        {
            Status = "正在执行 hf felica info：读取 IDm、IC 型号、系统码和服务列表…";
            var result = await Service.FelicaInfoAsync(noIcOptimizations: false, CancellationToken.None);
            var info = AdvancedCardParser.ParseFelicaInfo(result.RawText);
            Output = result.RawText;
            if (!info.HasCard)
            {
                ClearInfo();
                Status = "没有检测到 FeliCa（ISO 18092）卡；把卡贴到天线中央后重试。";
                return;
            }

            Idm = info.Idm ?? "";
            Code = info.Code ?? "";
            NfcId2 = info.NfcId2 ?? "";
            MfgDate = info.MfgDate ?? "";
            Pmm = info.Pmm ?? "";
            IcCode = info.IcCode ?? "";
            Mrt = info.Mrt ?? "";
            Systems = info.SystemCodes.Count == 0 ? "（未列出）" : string.Join(" / ", info.SystemCodes);
            Status = $"FeliCa：IDm {Idm}，IC {IcCode}，发现 {info.SystemCodes.Count} 个系统码。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task Dump()
    {
        try
        {
            var baseName = Path.Combine(Service.OutputDirectory(),
                HexUtil.SafeFileName($"hf-felica-{(string.IsNullOrWhiteSpace(Idm) ? DateTime.Now.ToString("yyyyMMddHHmmss") : Idm)}"));
            Status = "正在执行 hf felica dump：先发现系统 / 服务，再逐块读取并写 JSON，可能需要几十秒到几分钟…";
            var result = await Service.FelicaDumpAsync(string.IsNullOrWhiteSpace(Idm) ? null : Idm, baseName, 3, CancellationToken.None);
            Output = result.RawText;
            RefreshFiles();
            Status = result.LooksSuccessful
                ? "FeliCa dump 完成，JSON 已写入应用输出目录。"
                : "FeliCa dump 未完成，查看右侧输出和设备控制台。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task LiteDump()
    {
        try
        {
            Status = "正在执行 hf felica litedump：只读 Lite 服务，真正读卡时最长约 200 秒…";
            var result = await Service.FelicaLiteDumpAsync(string.IsNullOrWhiteSpace(Idm) ? null : Idm,
                string.IsNullOrWhiteSpace(LiteKey) ? null : LiteKey, CancellationToken.None);
            Output = result.RawText;
            Status = result.LooksSuccessful ? "FeliCa Lite dump 完成。" : "FeliCa Lite dump 未完成，查看输出。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task ReadBlock()
    {
        try
        {
            Status = "正在执行 hf felica rdbl：读取认证要求不高的服务块…";
            var result = await Service.FelicaReadBlockAsync(string.IsNullOrWhiteSpace(Idm) ? null : Idm,
                ServiceNumber, ServiceCode, BlockNumber, BlockElement, CancellationToken.None);
            Output = result.RawText;
            var blocks = AdvancedCardParser.ParseFelicaBlocks(result.RawText);
            if (blocks.Count == 0)
            {
                Status = "块读取失败：服务码 / 块号不对，或该服务需要认证。";
                return;
            }

            var summary = string.Join("；", blocks.Select(kv => $"块 {kv.Key:X4}：{kv.Value}"));
            Status = summary.Length > 160 ? summary[..160] + "…" : summary;
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private void RefreshFiles()
    {
        RecentFiles.Clear();
        var dir = Service.OutputDirectory();
        if (!Directory.Exists(dir)) return;
        foreach (var file in Directory.EnumerateFiles(dir, "hf-felica*", SearchOption.AllDirectories)
                     .OrderByDescending(File.GetLastWriteTime).Take(40))
        {
            RecentFiles.Add(file);
        }
    }

    private void ClearInfo()
    {
        Idm = "";
        Code = "";
        NfcId2 = "";
        MfgDate = "";
        Pmm = "";
        IcCode = "";
        Mrt = "";
        Systems = "";
    }
}
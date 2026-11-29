using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;

namespace ProxPocket.App.ViewModels;

public sealed class Iso15ViewModel : PageViewModelBase
{
    private string _uid = "";
    private string _dsfid = "";
    private string _afi = "";
    private string _memory = "";
    private string _pageSizeText = "4";
    private string _pageCountText = "32";
    private string _targetPage = "0";
    private string _pageData = "";
    private string _newUid = "";
    private string _ntagKey = "";
    private string _mfuBlock = "4";
    private string _mfuSummary = "";
    private string _ndefUri = "";
    private string _ndefText = "";
    private string _ndefLang = "zh";
    private string _ndefOutput = "";
    private string _currentDumpFile = "";
    private string _status = "ISO15693 / Ultralight：读页与写页都按 v4.23346 客户端语法拼装。";
    private bool _gen2;
    private bool _gen3;

    public Iso15ViewModel(Pm3Service service) : base(service)
    {
        ReadCardCommand = new AsyncRelayCommand(() => ReadCard());
        DumpCommand = new AsyncRelayCommand(() => Dump());
        RestoreCommand = new AsyncRelayCommand(() => Restore());
        ReadPageCommand = new AsyncRelayCommand(() => ReadPage());
        WritePageCommand = new AsyncRelayCommand(() => WritePage());
        WriteDsfidCommand = new AsyncRelayCommand(() => WriteDsfid());
        SetUidCommand = new AsyncRelayCommand(() => SetUid());
        NtagDumpCommand = new AsyncRelayCommand(() => NtagDump());
        NtagInfoCommand = new AsyncRelayCommand(() => NtagInfo());
        NtagReadBlockCommand = new AsyncRelayCommand(() => NtagReadBlock());
        NdefReadCommand = new AsyncRelayCommand(() => NdefRead());
        NdefWriteUriCommand = new AsyncRelayCommand(() => NdefWriteUri());
        NdefWriteTextCommand = new AsyncRelayCommand(() => NdefWriteText());
        NdefFormatCommand = new AsyncRelayCommand(() => NdefFormat());
        LoadFileCommand = new RelayCommand(_ => LoadFile());
        RefreshFilesCommand = new RelayCommand(_ => RefreshFiles());
    }

    public override string Title => "ISO15693 / Ultralight";

    public string Uid { get => _uid; set => SetProperty(ref _uid, value); }
    public string Dsfid { get => _dsfid; set => SetProperty(ref _dsfid, value); }
    public string Afi { get => _afi; set => SetProperty(ref _afi, value); }
    public string Memory { get => _memory; set => SetProperty(ref _memory, value); }
    public string PageSizeText { get => _pageSizeText; set => SetProperty(ref _pageSizeText, value); }
    public string PageCountText { get => _pageCountText; set => SetProperty(ref _pageCountText, value); }
    public string TargetPage { get => _targetPage; set => SetProperty(ref _targetPage, value); }
    public string PageData { get => _pageData; set => SetProperty(ref _pageData, value); }
    public string NewUid { get => _newUid; set => SetProperty(ref _newUid, value); }
    public string NtagKey { get => _ntagKey; set => SetProperty(ref _ntagKey, value); }
    public string MfuBlock { get => _mfuBlock; set => SetProperty(ref _mfuBlock, value); }
    public string MfuSummary { get => _mfuSummary; set => SetProperty(ref _mfuSummary, value); }
    public string NdefUri { get => _ndefUri; set => SetProperty(ref _ndefUri, value); }
    public string NdefText { get => _ndefText; set => SetProperty(ref _ndefText, value); }
    public string NdefLang { get => _ndefLang; set => SetProperty(ref _ndefLang, value); }
    public string NdefOutput { get => _ndefOutput; set => SetProperty(ref _ndefOutput, value); }
    public string CurrentDumpFile { get => _currentDumpFile; set => SetProperty(ref _currentDumpFile, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public bool Gen2 { get => _gen2; set => SetProperty(ref _gen2, value); }
    public bool Gen3 { get => _gen3; set => SetProperty(ref _gen3, value); }

    public ObservableCollection<BlockRow> Pages { get; } = [];
    public ObservableCollection<string> RecentFiles { get; } = [];

    public AsyncRelayCommand ReadCardCommand { get; }
    public AsyncRelayCommand DumpCommand { get; }
    public AsyncRelayCommand RestoreCommand { get; }
    public AsyncRelayCommand ReadPageCommand { get; }
    public AsyncRelayCommand WritePageCommand { get; }
    public AsyncRelayCommand WriteDsfidCommand { get; }
    public AsyncRelayCommand SetUidCommand { get; }
    public AsyncRelayCommand NtagDumpCommand { get; }
    public AsyncRelayCommand NtagInfoCommand { get; }
    public AsyncRelayCommand NtagReadBlockCommand { get; }
    public AsyncRelayCommand NdefReadCommand { get; }
    public AsyncRelayCommand NdefWriteUriCommand { get; }
    public AsyncRelayCommand NdefWriteTextCommand { get; }
    public AsyncRelayCommand NdefFormatCommand { get; }
    public RelayCommand LoadFileCommand { get; }
    public RelayCommand RefreshFilesCommand { get; }

    private async Task ReadCard()
    {
        var result = await Service.RunAsync("hf 15 reader", CancellationToken.None, 90);
        var card = CardParser.Parse15Reader(result.RawText);
        if (card.Uid is null)
        {
            Status = "未读到 ISO15693 卡，放卡后重试。";
            return;
        }
        Uid = card.Uid;
        PageSizeText = card.BlockSize.ToString();
        PageCountText = card.BlockCount > 0 ? card.BlockCount.ToString() : PageSizeText;
        Memory = card.TypeGuess ?? card.TagText ?? "";
        Status = $"ISO15693：UID {Uid} / {Memory}";
        RefreshFiles();
    }

    private async Task Dump()
    {
        if (!EnsureWrite()) return;
        var baseName = Path.Combine(Service.OutputDirectory(), HexUtil.SafeFileName($"hf-15-{(string.IsNullOrWhiteSpace(Uid) ? DateTime.Now.ToString("yyyyMMddHHmmss") : Uid)}"));
        var result = await Service.Dump15Async(Uid, baseName, CancellationToken.None);
        RefreshFiles();
        Status = result.LooksSuccessful ? "ISO15693 dump 完成。" : "ISO15693 dump 未完成，查看控制台。";
    }

    private async Task Restore()
    {
        if (!EnsureWrite()) return;
        if (!ConfirmDump()) return;
        var result = await Service.Restore15Async(Uid, CurrentDumpFile, CancellationToken.None);
        Status = result.LooksSuccessful ? "ISO15693 restore 执行完成。" : "ISO15693 restore 失败。";
    }

    private async Task ReadPage()
    {
        if (!int.TryParse(TargetPage, out var page))
        {
            Status = "页号需要是数字。";
            return;
        }
        var result = await Service.RunAsync($"hf 15 rdbl -b {page}{(string.IsNullOrWhiteSpace(Uid) ? " -*" : $" -u {HexUtil.Normalize(Uid, 8)}")}", CancellationToken.None, 60);
        PageData = ExtractData(result.RawText);
        Status = string.IsNullOrEmpty(PageData) ? "读取该页失败。" : $"页 {page}：{PageData}";
    }

    private async Task WritePage()
    {
        if (!EnsureWrite()) return;
        if (!int.TryParse(TargetPage, out var page))
        {
            Status = "页号需要是数字。";
            return;
        }
        if (MessageBox.Show($"确认写入 ISO15693 页 {page}？\n{HexUtil.Normalize(PageData, 4)}", "写卡确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }
        var result = await Service.Write15BlockAsync(Uid, page, PageData, CancellationToken.None);
        Status = result.LooksSuccessful ? $"页 {page} 写入完成。" : $"页 {page} 写入失败。";
    }

    private async Task WriteDsfid()
    {
        if (!EnsureWrite()) return;
        if (!int.TryParse(Dsfid, out var dsfid))
        {
            Status = "DSFID 需要是数字。";
            return;
        }
        var result = await Service.Write15DsfidAsync(Uid, dsfid, CancellationToken.None);
        Status = result.LooksSuccessful ? $"DSFID {dsfid} 写入完成。" : "DSFID 写入失败。";
    }

    private async Task SetUid()
    {
        if (!EnsureWrite()) return;
        if (MessageBox.Show($"确认把 UID 改为 {HexUtil.Normalize(NewUid, 8)}？该操作只对可改 UID 的兼容卡有效，且可能不可逆。", "写卡确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }
        var result = await Service.Set15UidAsync(NewUid, Gen2, Gen3, CancellationToken.None);
        Status = result.LooksSuccessful ? "UID 写入命令执行完成。" : "UID 写入失败。";
    }

    private async Task NtagDump()
    {
        if (!EnsureWrite()) return;
        try
        {
            var baseName = Path.Combine(Service.OutputDirectory(), HexUtil.SafeFileName($"hf-mf-u-{(string.IsNullOrWhiteSpace(Uid) ? DateTime.Now.ToString("yyyyMMddHHmmss") : Uid)}"));
            var result = await Service.DumpUltralightAsync(Uid, baseName, NtagKey, CancellationToken.None);
            RefreshFiles();
            Status = result.LooksSuccessful ? "Ultralight / NTAG dump 完成。" : "Ultralight dump 未完成，可能需要密钥。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task NtagInfo()
    {
        try
        {
            Status = "正在执行 hf mfu info：识别型号、内存、锁位、签名和计数器…";
            var result = await Service.MfuInfoAsync(NtagKey, CancellationToken.None);
            var info = AdvancedCardParser.ParseMfuInfo(result.RawText);
            if (string.IsNullOrWhiteSpace(info.Uid) && string.IsNullOrWhiteSpace(info.Type))
            {
                MfuSummary = "";
                Status = "hf mfu info 没有识别到 Ultralight / NTAG 卡；ISO15693 卡请用上面的「读卡」。";
                return;
            }

            MfuSummary = FormatMfu(info);
            Status = $"NTAG / Ultralight：{info.Type ?? "未知型号"} / UID {info.Uid ?? "-"}";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task NtagReadBlock()
    {
        if (!int.TryParse(MfuBlock, out var block) || block < 0)
        {
            Status = "NTAG 块号需要是 0 或正整数。";
            return;
        }

        try
        {
            var result = await Service.MfuReadBlockAsync(block, NtagKey, CancellationToken.None);
            var blocks = AdvancedCardParser.ParseMfuBlocks(result.RawText);
            if (blocks.Count == 0)
            {
                NdefOutput = result.RawText;
                Status = $"块 {block} 读取失败：需要密码或块号超出范围。";
                return;
            }

            NdefOutput = string.Join(Environment.NewLine, blocks.Select(kv => $"块 {kv.Key:D2}：{kv.Value}"));
            Status = $"块 {block}：{blocks.GetValueOrDefault(block, "见输出")}";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task NdefRead()
    {
        try
        {
            Status = "正在执行 hf mfu ndefread…";
            var result = await Service.MfuNdefReadAsync(NtagKey, CancellationToken.None);
            NdefOutput = result.RawText;
            Status = result.LooksSuccessful ? "NDEF 读取完成。" : "NDEF 读取失败：卡未格式化或需要密码。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task NdefWriteUri()
    {
        if (!EnsureWrite()) return;
        if (string.IsNullOrWhiteSpace(NdefUri))
        {
            Status = "先填写要写入 NDEF 的 URI。";
            return;
        }
        if (MessageBox.Show($"确认把 NDEF URI 写入标签？\n{NdefUri}", "写卡确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            var result = await Service.MfuNdefWriteUriAsync(NdefUri, NtagKey, CancellationToken.None);
            NdefOutput = result.RawText;
            Status = result.LooksSuccessful ? "NDEF URI 写入完成。" : "NDEF URI 写入失败：标签需先有 Capability Container（可先格式化）。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task NdefWriteText()
    {
        if (!EnsureWrite()) return;
        if (string.IsNullOrWhiteSpace(NdefText))
        {
            Status = "先填写要写入 NDEF 的文本。";
            return;
        }
        if (MessageBox.Show($"确认把 NDEF 文本写入标签？\n{NdefText}", "写卡确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            var result = await Service.MfuNdefWriteTextAsync(NdefText, NdefLang, NtagKey, CancellationToken.None);
            NdefOutput = result.RawText;
            Status = result.LooksSuccessful ? "NDEF 文本写入完成。" : "NDEF 文本写入失败：标签需先有 Capability Container（可先格式化）。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task NdefFormat()
    {
        if (!EnsureWrite()) return;
        if (MessageBox.Show("确认格式化标签的 NDEF 区？会写 Capability Container 并清空现有 NDEF 内容，块 3 是 OTP，写入不可逆。",
                "写卡确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            var result = await Service.MfuNdefFormatAsync(erase: true, NtagKey, CancellationToken.None);
            NdefOutput = result.RawText;
            Status = result.LooksSuccessful ? "NDEF 格式化完成。" : "NDEF 格式化失败：型号未知或 Capability Container 不可写。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private static string FormatMfu(MfuInfo info)
    {
        var lines = new List<string>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) lines.Add($"{label}：{value}");
        }

        Add("型号", info.Type);
        Add("UID", info.Uid);
        Add("Lock", info.Lock);
        Add("OTP", info.Otp);
        Add("版本", info.Version);
        Add("容量", info.Size);
        Add("签名校验", info.Signature);
        Add("计数器", info.Counter);
        Add("NDEF CC", info.NdefContainer);
        Add("NDEF 容量", info.NdefMemory);
        return string.Join(Environment.NewLine, lines);
    }

    private void LoadFile()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Dump 文件|*.bin;*.eml;*.json;*.dump|所有文件|*.*",
            InitialDirectory = Service.OutputDirectory()
        };
        if (dlg.ShowDialog() != true) return;
        CurrentDumpFile = dlg.FileName;
        try
        {
            var dump = DumpService.Load(dlg.FileName, "ISO15693");
            Uid = dump.Uid ?? Uid;
            Pages.Clear();
            for (var i = 0; i < dump.Blocks.Count; i++)
            {
                Pages.Add(new BlockRow { Index = i, Data = HexUtil.ToHex(dump.Blocks[i]) });
            }
            Status = $"已载入 {Path.GetFileName(dlg.FileName)}，共 {dump.Blocks.Count} 页。";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "载入 dump 失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RefreshFiles()
    {
        RecentFiles.Clear();
        var dir = Service.OutputDirectory();
        if (!Directory.Exists(dir)) return;
        foreach (var file in Directory.EnumerateFiles(dir, "hf-*", SearchOption.AllDirectories)
                     .Where(f =>
                     {
                         var name = Path.GetFileName(f);
                         return name.StartsWith("hf-15", StringComparison.OrdinalIgnoreCase)
                                || name.StartsWith("hf-mf-u", StringComparison.OrdinalIgnoreCase);
                     })
                     .OrderByDescending(File.GetLastWriteTime).Take(40))
        {
            RecentFiles.Add(file);
        }
    }

    private bool ConfirmDump()
    {
        if (string.IsNullOrWhiteSpace(CurrentDumpFile) || !File.Exists(CurrentDumpFile))
        {
            MessageBox.Show("请先选择一个 ISO15693 dump 文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        return MessageBox.Show("确认把当前 dump 写回卡片？这会覆盖目标卡数据。", "写卡确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
    }

    private static string ExtractData(string text)
    {
        foreach (var line in text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var hex = HexUtil.Normalize(line);
            if (hex.Length >= 8 && hex.All(Uri.IsHexDigit)) return hex;
        }
        return "";
    }

    private bool EnsureWrite()
    {
        if (Service.Settings.AllowWriteCommands)
        {
            return true;
        }
        MessageBox.Show("写入命令已在设备页关闭。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }
}

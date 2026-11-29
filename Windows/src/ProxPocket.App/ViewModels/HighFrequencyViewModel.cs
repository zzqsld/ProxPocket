using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;
using ProxPocket.Core.Transport;

namespace ProxPocket.App.ViewModels;

public sealed class HighFrequencyViewModel : PageViewModelBase
{
    private string _uid = "";
    private string _atqa = "0004";
    private string _sak = "08";
    private string _cardSize = "1K";
    private string _dictionaryFileName = "mfc_common_keys.dic";
    private string _keyA = "FFFFFFFFFFFF";
    private string _keyB = "FF078069";
    private string _customKey = "";
    private string _knownTargetKey = "";
    private string _currentDumpFile = "";
    private string _dumpInfo = "还没有载入这张卡的数据。";
    private string _status = "M1：S50 / M1 / CUID / FUID / UFUID；UID 与扇区数据从 v4.23346 客户端输出解析。";
    private CardDumpData? _loadedDump;
    private bool _useKeyA = true;
    private bool _useKeyB = true;
    private bool _fillEmulator = true;
    private bool _skipDefaultKeys;
    private int? _targetBlock;
    private int _nestedInputBlock;
    private int _nestedTargetBlock = 4;
    private bool _nestedTargetA = true;
    private bool _forceWrite;
    private bool _includeBlockZero;
    private MifareSectorRow? _selectedSector;
    private CancellationTokenSource? _unlockCts;
    private string _cardClass = "还没做过卡片识别。";
    private bool _mifareClassicDetected;
    private string _detectedType = "";
    /// <summary>会话级开关（不落盘）：勾选后本次运行不使用这张卡之前记录的历史密钥，重启软件后恢复。</summary>
    private bool _disableCardHistoryKeys;
    private string _liveStatus = "先点「读卡类型」识别卡片；解密点「一键解析」，知道至少一把密钥用「知一求全」。";
    private bool _hasBlock0BccProblem;
    private string _block0BccWarning = "";

    public HighFrequencyViewModel(Pm3Service service) : base(service)
    {
        RebuildSectors(16);

        PopulateUnlockSteps();
        CancelUnlockCommand = new RelayCommand(_ => CancelUnlock(), _ => _unlockCts is not null);
        ReadTypeCommand = new AsyncRelayCommand(() => ReadType());
        DictScanCommand = new AsyncRelayCommand(() => DictScan());
        AutoPwnCommand = new AsyncRelayCommand(() => AutoPwn());
        SeedUnlockCommand = new AsyncRelayCommand(() => SeedUnlock());
        BruteForceCommand = new AsyncRelayCommand(() => BruteForce());
        NestedCommand = new AsyncRelayCommand(() => Nested());
        HardNestedCommand = new AsyncRelayCommand(() => HardNested());
        DumpCommand = new AsyncRelayCommand(() => Dump());
        LoadFileCommand = new RelayCommand(_ => LoadFile());
        SaveFileCommand = new RelayCommand(_ => SaveFile());
        WriteSectorTrailerCommand = new AsyncRelayCommand(() => WriteSectorTrailer());
        ReadSelectedBlockCommand = new AsyncRelayCommand(() => ReadSelectedBlockAsync());
        SimulateFromDumpCommand = new AsyncRelayCommand(() => Simulate());
        ReloadRecentFilesCommand = new RelayCommand(_ => ReloadRecentFiles());
        RefreshDictionariesCommand = new RelayCommand(_ => RefreshDictionaries());
        SyncCardCommand = new AsyncRelayCommand(() => SyncCardToDumpAsync());
        WriteWholeCardCommand = new AsyncRelayCommand(() => WriteWholeCard());
        FormatCardCommand = new AsyncRelayCommand(() => FormatCard());
        SetUidCommand = new AsyncRelayCommand(() => SetUid());
        FixBccCommand = new RelayCommand(_ => FixBlock0Bcc());
    }

    private static string ReadTiming(TimeSpan commandTime, TimeSpan? parseTime = null)
    {
        var timing = $"命令端到端 {commandTime.TotalSeconds:F1} 秒（含客户端启动、设备响应和输出接收）";
        return parseTime is null
            ? $" {timing}。"
            : $" {timing}；本地解析/载入 {parseTime.Value.TotalMilliseconds:F0} 毫秒。";
    }

    /// <summary>密钥表原文，主窗口用它把解出的密钥写进本地密钥库。</summary>
    public event EventHandler<KeyTableEventArgs>? KeyTableResolved;

    public override string Title => "ISO14443A";

    public string Uid { get => _uid; set => SetProperty(ref _uid, value); }
    public string Atqa { get => _atqa; set => SetProperty(ref _atqa, value); }
    public string Sak { get => _sak; set => SetProperty(ref _sak, value); }
    public string CardSize { get => _cardSize; set => SetProperty(ref _cardSize, value); }
    public string DictionaryFileName { get => _dictionaryFileName; set => SetProperty(ref _dictionaryFileName, value); }
    public string KeyA { get => _keyA; set => SetProperty(ref _keyA, value); }
    public string KeyB { get => _keyB; set => SetProperty(ref _keyB, value); }
    public string CustomKey { get => _customKey; set => SetProperty(ref _customKey, value); }
    public string KnownTargetKey { get => _knownTargetKey; set => SetProperty(ref _knownTargetKey, value); }
    public string CurrentDumpFile { get => _currentDumpFile; set => SetProperty(ref _currentDumpFile, value); }
    public string DumpInfo { get => _dumpInfo; set => SetProperty(ref _dumpInfo, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public string CardClass { get => _cardClass; set => SetProperty(ref _cardClass, value); }
    /// <summary>实时自然语言状态：当前在做什么、接下来要做什么。</summary>
    public string LiveStatus { get => _liveStatus; set => SetProperty(ref _liveStatus, value); }
    /// <summary>
    /// 临时禁用这张卡的历史密钥：勾选后解密不再用「卡号字典」里记录过的旧密钥，
    /// 重新走完整破解流程。只在本次软件运行期间有效，下次启动自动恢复使用历史密钥。
    /// </summary>
    public bool DisableCardHistoryKeys { get => _disableCardHistoryKeys; set => SetProperty(ref _disableCardHistoryKeys, value); }
    public bool UseKeyA { get => _useKeyA; set => SetProperty(ref _useKeyA, value); }
    public bool UseKeyB { get => _useKeyB; set => SetProperty(ref _useKeyB, value); }
    public bool FillEmulator { get => _fillEmulator; set => SetProperty(ref _fillEmulator, value); }
    public bool SkipDefaultKeys { get => _skipDefaultKeys; set => SetProperty(ref _skipDefaultKeys, value); }
    public int? TargetBlock { get => _targetBlock; set => SetProperty(ref _targetBlock, value); }
    public int NestedInputBlock { get => _nestedInputBlock; set => SetProperty(ref _nestedInputBlock, value); }
    public int NestedTargetBlock { get => _nestedTargetBlock; set => SetProperty(ref _nestedTargetBlock, value); }
    public bool NestedTargetA { get => _nestedTargetA; set => SetProperty(ref _nestedTargetA, value); }
    public bool ForceWrite { get => _forceWrite; set => SetProperty(ref _forceWrite, value); }
    /// <summary>整卡写入时是否连块 0（卡号）一起写；只有 UID/CUID 克隆卡能写进，普通 M1 会跳过。</summary>
    public bool IncludeBlockZero { get => _includeBlockZero; set => SetProperty(ref _includeBlockZero, value); }
    /// <summary>当前载入的 dump 块 0 卡号 BCC 校验不符（写卡前必须修复）。</summary>
    public bool HasBlock0BccProblem { get => _hasBlock0BccProblem; set => SetProperty(ref _hasBlock0BccProblem, value); }
    public string Block0BccWarning { get => _block0BccWarning; set => SetProperty(ref _block0BccWarning, value); }
    public MifareSectorRow? SelectedSector
    {
        get => _selectedSector;
        set
        {
            if (SetProperty(ref _selectedSector, value))
            {
                if (value is not null)
                {
                    KeyA = value.KeyA;
                    KeyB = value.KeyB;
                }
            }
        }
    }

    public ObservableCollection<MifareSectorRow> Sectors { get; } = [];
    public ObservableCollection<UnlockStepRow> UnlockSteps { get; } = [];
    public ObservableCollection<BlockRow> DumpBlocks { get; } = [];
    public ObservableCollection<string> DictionaryFiles { get; } = [];
    public ObservableCollection<string> RecentFiles { get; } = [];

    public AsyncRelayCommand ReadTypeCommand { get; }
    public AsyncRelayCommand DictScanCommand { get; }
    public AsyncRelayCommand AutoPwnCommand { get; }
    public AsyncRelayCommand SeedUnlockCommand { get; }
    public AsyncRelayCommand BruteForceCommand { get; }
    public AsyncRelayCommand NestedCommand { get; }
    public AsyncRelayCommand HardNestedCommand { get; }
    public AsyncRelayCommand DumpCommand { get; }
    public RelayCommand LoadFileCommand { get; }
    public RelayCommand SaveFileCommand { get; }
    public AsyncRelayCommand WriteSectorTrailerCommand { get; }
    public AsyncRelayCommand ReadSelectedBlockCommand { get; }
    public AsyncRelayCommand SimulateFromDumpCommand { get; }
    public RelayCommand ReloadRecentFilesCommand { get; }
    public RelayCommand RefreshDictionariesCommand { get; }
    public RelayCommand CancelUnlockCommand { get; }
    public AsyncRelayCommand SyncCardCommand { get; }
    public AsyncRelayCommand WriteWholeCardCommand { get; }
    public AsyncRelayCommand FormatCardCommand { get; }
    public AsyncRelayCommand SetUidCommand { get; }
    public RelayCommand FixBccCommand { get; }

    /// <summary>从拖拽/对话框导入 dump 文件到数据区。</summary>
    public void LoadDroppedFile(string path) => LoadFromPath(path);

    public void SyncDictionaries()
    {
        RefreshDictionaries();
        ReloadRecentFiles();
    }

    private async Task ReadType(bool mifareOnly = false)
    {
        Uid = "";
        Atqa = "";
        Sak = "";
        _mifareClassicDetected = false;
        _detectedType = "";
        ClearCurrentDump();
        RebuildSectors(SectorCount(CardSize));
        CardClass = "";
        LiveStatus = "正在识别卡片…";

        // 先试最快的 hf 14a reader：M1/Ultralight/CPU 卡都是 14A，占绝大多数，2 秒内出结果；
        // 读不到再跑完整 hf search（依次试 14B/ISO15693/FeliCa/iCLASS 等卡型，通常 20–40 秒）。
        // 一键解析只需要 M1，不做全协议回退。
        Status = "正在执行 hf 14a reader 确认 UID 和卡型…";
        var commandTimer = Stopwatch.StartNew();
        var result = await Service.RunAsync("hf 14a reader", CancellationToken.None, 90);
        var parseTimer = Stopwatch.StartNew();
        var card = CardParser.Parse14aReader(result.RawText);
        if (!mifareOnly && string.IsNullOrWhiteSpace(card.Uid))
        {
            Status = "14A 未读到卡，执行完整 hf search（14B / ISO15693 / FeliCa / iCLASS 等）…";
            result = await Service.RunAsync("hf search", CancellationToken.None, 180);
            card = CardParser.ParseHfSearch(result.RawText);
        }
        commandTimer.Stop();
        parseTimer.Stop();
        var timing = ReadTiming(commandTimer.Elapsed, parseTimer.Elapsed);
        if (string.IsNullOrWhiteSpace(card.Uid) && string.IsNullOrWhiteSpace(card.TypeGuess))
        {
            var reason = result.Lines.LastOrDefault(l => l.Kind is Pm3OutputKind.Error or Pm3OutputKind.Warning)?.Text;
            Status = $"没读到卡：{reason ?? "输出里没有找到 UID"}。把卡片放到天线中央再试一次。{timing}";
            LiveStatus = "没有读到卡片。把卡片平放在天线中央，再点「读卡类型」。";
            return;
        }

        Uid = card.Uid ?? "";
        Atqa = card.Atqa ?? "";
        Sak = card.Sak ?? "";
        _detectedType = card.TypeGuess ?? card.Protocol;
        if (card.TypeGuess?.StartsWith("M1", StringComparison.Ordinal) == true)
        {
            _mifareClassicDetected = true;
            CardSize = card.TypeGuess.Contains("4K", StringComparison.OrdinalIgnoreCase) ? "4K"
                : card.TypeGuess.Contains("2K", StringComparison.OrdinalIgnoreCase) ? "2K"
                : card.TypeGuess.Contains("Mini", StringComparison.OrdinalIgnoreCase) ? "Mini"
                : "1K";
            RebuildSectors(SectorCount(CardSize));
            Status = $"读卡：{card.Protocol} / {card.TypeGuess} / UID {Uid} / ATQA {Atqa} / SAK {Sak}。只读了类型，没有读数据块；要读 dump 点“同步当前卡片”，要解卡点“一键解析”。{timing}";
            LiveStatus = $"这是一张 MIFARE Classic {CardSize} 卡（{card.Protocol}，卡号 {Uid}，共 {SectorCount(CardSize)} 个扇区）。" +
                         "下一步：点「一键解析」自动破解全部扇区密钥；知道至少一把密钥用「知一求全」；只想先试常见密码点「字典扫描」。";
            return;
        }

        LiveStatus = $"这是一张 {card.TypeGuess ?? card.Protocol} 卡（卡号 {(Uid.Length == 0 ? "未解析出来" : Uid)}），" +
                     "不是 MIFARE Classic，本页的扇区表和 M1 解密流程不适用，请到对应的卡片页面操作。";
        Status = $"读卡：{card.Protocol} / {card.TypeGuess ?? "未知卡型"} / UID {(Uid.Length == 0 ? "未解析出来" : Uid)}。这不是 MIFARE Classic，高频页的扇区表和破解流程不适用" +
                 (card.Protocol.Contains("15693", StringComparison.OrdinalIgnoreCase) ? "；ISO15693/Ultralight 请用「ISO15693 / Ultralight」页。" : "。") + timing;
    }

    /// <summary>读取当前卡片 dump；只载入本次命令新生成的文件，避免误用历史文件。</summary>
    private async Task SyncCardToDumpAsync()
    {
        if (string.IsNullOrWhiteSpace(Uid))
        {
            ClearCurrentDump();
            DumpInfo = "先读卡拿到 UID。";
            return;
        }

        ClearCurrentDump();
        var previousFiles = CaptureDumpFiles(Uid);

        var baseName = Path.Combine(Service.OutputDirectory(), HexUtil.SafeFileName($"hf-mf-{Uid}-{DateTime.Now:yyyyMMddHHmmss}"));
        // 客户端 dump 必须显式给 -k，否则它会去找 hf-mf-<UID>-key.bin 并报 “can't find”。这里把表格里的密钥写成 key.bin。
        var commandTimer = Stopwatch.StartNew();
        var result = await Service.DumpMifareAsync(CardSize, baseName, KnownKeyMap(), CancellationToken.None);
        commandTimer.Stop();
        ReloadRecentFiles();
        var produced = FindFreshDumpFile(previousFiles, Uid);
        if (produced is not null)
        {
            var parseTimer = Stopwatch.StartNew();
            LoadFromPath(produced);
            parseTimer.Stop();
            Status = $"读卡 dump 完成并同步：{Path.GetFileName(produced)}。{ReadTiming(commandTimer.Elapsed, parseTimer.Elapsed)}";
            return;
        }

        DumpInfo = $"UID {Uid} 还没有能读出来的数据块，密钥不对就 dump 不到。";
        Status = result.LooksSuccessful
            ? $"客户端说 dump 完成，但没找到输出文件，看底部日志确认文件名。{ReadTiming(commandTimer.Elapsed)}"
            : $"读不出这张卡的数据块：先做字典扫描或一键解析拿到密钥，再点“同步当前卡片”。{ReadTiming(commandTimer.Elapsed)}";
    }

    private async Task DictScan()
    {
        if (!EnsureWrite()) return;
        var result = await Service.DictScanAsync(CardSize, Path.GetFileName(DictionaryFileName), CustomKey, UseKeyA, UseKeyB, TargetBlock, FillEmulator, SkipDefaultKeys, CancellationToken.None);
        ApplyKeyTable(result.RawText);
        Status = result.LooksSuccessful ? "字典扫描完成，已更新能解析到的扇区密钥。" : "字典扫描未完全成功，查看底部日志。";
    }

    /// <summary>
    /// 一键解析。不是一条 hf mf autopwn，而是 <see cref="MfcUnlockPipeline"/> 的分级流水线：
    /// info 分类 → 魔法卡直读 → 默认密钥/密钥库 → 后门直读 → staticnested → nested → sen → brute → darkside → 整本字典 → dump。
    /// 每步的结果和用时都显示在「解密步骤」面板里，可以中途取消。
    /// </summary>
    private Task AutoPwn() => RunUnlock(null, 0, false);

    /// <summary>
    /// 知一求全：弹窗输入一把已知密钥，从它级联推出其余扇区——
    /// 比从零破解快得多，也不需要卡片有任何漏洞。
    /// </summary>
    private async Task SeedUnlock()
    {
        var dlg = new Views.SeedKeyDialog { Owner = Application.Current?.MainWindow };
        // 把「附加密钥」里已经填好的值带进弹窗，省得用户再抄一遍。
        var preset = HexUtil.Normalize(CustomKey);
        dlg.Preset(preset.Length == 12 ? preset : "");
        if (dlg.ShowDialog() != true) return;
        Status = $"知一求全：用块 {dlg.SeedBlock} 的 {(dlg.IsKeyB ? "Key B" : "Key A")} 密钥 {dlg.SeedKey} 做种子开始级联…";
        await RunUnlock(dlg.SeedKey, dlg.SeedBlock, dlg.IsKeyB);
    }

    private async Task RunUnlock(string? seedKey, int seedBlock, bool seedKeyB)
    {
        if (!EnsureWrite()) return;

        if (string.IsNullOrWhiteSpace(Uid))
        {
            await ReadType(mifareOnly: true);
            if (string.IsNullOrWhiteSpace(Uid)) return;
            if (!_mifareClassicDetected)
            {
                Status = $"一键解析只处理 MIFARE Classic，读到的卡是 {_detectedType}，没有跑破解流程。";
                return;
            }
        }

        ResetUnlockSteps();
        var cts = new CancellationTokenSource();
        _unlockCts = cts;
        Status = "解密开始：先 hf mf info 给卡片分类，再按代价从低到高逐级尝试。";
        LiveStatus = seedKey is null
            ? "正在识别卡片类型…"
            : $"正在识别卡片类型…认完后会直接用你给的块 {seedBlock} {(seedKeyB ? "Key B" : "Key A")} 密钥做种子开始级联。";
        try
        {
            var options = new UnlockOptions
            {
                Size = CardSize,
                CandidateKeys = CandidateKeys(),
                OutputDirectory = Service.OutputDirectory(),
                AllowSlowAttacks = true,
                AllowDarkside = true,
                // 整本字典太慢，默认不跑；想啃字典请用「字典扫描」按钮。
                AllowDictionary = false,
                DictionaryFile = DictionaryFileName,
                SeedKey = seedKey,
                SeedBlock = seedBlock,
                SeedKeyB = seedKeyB
            };

            var pipeline = new MfcUnlockPipeline(Service);
            var progress = new Progress<UnlockStepUpdate>(ApplyUnlockStep);
            var result = await pipeline.RunAsync(options, progress, cts.Token);
            ApplyUnlockResult(result);
        }
        catch (Exception ex)
        {
            Status = $"解密中止：{ex.Message}";
            LiveStatus = $"解密中止：{ex.Message}";
        }
        finally
        {
            _unlockCts = null;
            cts.Dispose();
        }
    }

    private void CancelUnlock()
    {
        _unlockCts?.Cancel();
        Status = "已请求取消，正在等当前命令退出…";
    }

    private void PopulateUnlockSteps()
    {
        UnlockSteps.Clear();
        for (var i = 0; i < MfcUnlockPipeline.StepNames.Length; i++)
        {
            UnlockSteps.Add(new UnlockStepRow { Name = $"{i + 1}. {MfcUnlockPipeline.StepNames[i]}" });
        }
    }

    private void ResetUnlockSteps()
    {
        PopulateUnlockSteps();
        CardClass = "识别卡片中…";
    }

    private void ApplyUnlockStep(UnlockStepUpdate update)
    {
        if (update.Index < 0 || update.Index >= UnlockSteps.Count) return;
        var row = UnlockSteps[update.Index];
        row.Status = StatusText(update.Status);
        row.Detail = update.Detail;
        row.Seconds = update.Seconds > 0 ? $"{update.Seconds:F1}s" : "";
        if (update.Status == UnlockStepStatus.Running)
        {
            Status = $"{row.Name}：{update.Detail}";
            LiveStatus = FriendlyStep(update.Index, update.Detail);
        }
    }

    /// <summary>每个解密步骤的实时自然语言描述：当前在干什么，而不是干巴巴的步骤名。</summary>
    private static string FriendlyStep(int index, string detail) => index switch
    {
        0 => "正在识别卡片类型（芯片指纹 / 魔法卡 / 随机数特性）…",
        1 => "检测到魔法卡特征，正在用后门指令免密钥读取整张卡…",
        2 => "正在尝试默认密钥和本地密钥库，看有没有直接命中的…",
        3 => $"检测到万能后门密钥，正在用它逐块读取整张卡…（{detail}）",
        4 => "这张卡是静态随机数类型，正在用已知密钥推算其余扇区密钥…",
        5 => $"正在逐扇区运行 nested 攻击…（{detail}）",
        6 => "识别为 FM11RF08S，正在做静态加密 nonce 攻击：密钥全是随机值时最坏要约半小时，请耐心等待、别动卡片…",
        7 => "正在尝试常见弱密钥生成器（卡号派生、全 0/全 F 变体）…",
        8 => "手头没有任何已知密钥，正在用 darkside 攻击撬开第一把密钥（平均约 25 秒）…",
        9 => "正在翻整本字典逐密钥尝试，会比较久…",
        10 => "密钥已经凑齐，正在逐块读取整卡数据生成 dump…",
        _ => "正在执行解密步骤…"
    };

    private void ApplyUnlockResult(MfcUnlockResult result)
    {
        // Progress 回调是异步派发的，结束后用权威结果再刷一遍，避免最后一两步状态没跟上。
        for (var i = 0; i < UnlockSteps.Count && i < result.Steps.Count; i++)
        {
            var step = result.Steps[i];
            UnlockSteps[i].Status = StatusText(step.Status);
            UnlockSteps[i].Detail = step.Detail;
            UnlockSteps[i].Seconds = step.Seconds > 0 ? $"{step.Seconds:F1}s" : "";
        }

        if (result.Info is not null)
        {
            var info = result.Info;
            CardClass = $"{(info.Fingerprint ?? "型号未识别")} · 魔法卡 {info.MagicText} · {info.PrngText}"
                + (info.NonceText.Length > 0 ? $" · {info.NonceText}" : "")
                + (info.BackdoorKey is not null ? $" · 后门密钥 {info.BackdoorKey}"
                    : info.BackdoorSameAsKnownKey ? " · 后门 = 扇区 0 密钥"
                    : info.BackdoorUnknown ? " · 有后门但密钥未知" : "");
            if (string.IsNullOrWhiteSpace(Uid) && info.Uid is not null) Uid = info.Uid;
        }

        if (result.DumpPath is not null)
        {
            LoadFromPath(result.DumpPath);
        }

        ApplyUnlockKeys(result.Keys);
        if (MfcUnlockPipeline.FormatKeyTable(result.Keys) is { Length: > 0 } table)
        {
            // 复用主窗口的“密钥表 → 本地密钥库”链路。
            KeyTableResolved?.Invoke(this, new KeyTableEventArgs(Uid, table));
        }

        var solved = result.SolvedSectors;
        var total = result.TotalSectors;
        Status = result.Cancelled
            ? $"已取消：解出 {solved}/{total} 个扇区，已解出的密钥保留在表格里。"
            : result.DumpPath is not null
                ? $"解密完成：{solved}/{total} 个扇区，dump 已载入 {Path.GetFileName(result.DumpPath)}。"
                : solved > 0
                    ? $"解出 {solved}/{total} 个扇区；dump 需要全部密钥，还差 {total - solved} 个。"
                    : $"没能解出任何密钥（{total} 个扇区）。看底部日志和各步骤说明，换张卡或补「附加密钥」再试。";

        // 实时状态给出下一步该做什么的自然语言结论。
        LiveStatus = result.Cancelled
            ? $"已取消。解出的 {solved}/{total} 个扇区密钥保留在表格里；把卡片放稳后可以重新点「一键解析」继续。"
            : result.DumpPath is not null
                ? $"完成了：{solved}/{total} 个扇区密钥全部到手，整卡数据已经读出并载入下面的表格。可以直接查看、编辑数据块，或导出 dump 文件保存。"
                : solved > 0
                    ? $"解出了 {solved}/{total} 个扇区，还差 {total - solved} 个。接下来可以：① 把卡片放稳重试一次（射频抖动会拖累攻击）；② 知道其余任意一把密钥就填进「知一求全」继续级联；③ 用「字典扫描」啃整本字典。"
                    : $"这张卡的 {total} 个扇区一把密钥都没解出来——它没有后门、抗 darkside，离线攻击已经穷尽。接下来只有两条路：① 把 PM3 贴到这台卡的真读卡器上，用「读卡器攻击」（hf mf sim -x）借读卡器换一把密钥，再回来用「知一求全」级联；② 如果知道任意一把密钥，直接填进「知一求全」。";

        // 完全无解的情况单独弹提示，避免用户对着“失败”列表不知道发生了什么。
        if (!result.Cancelled && result.DumpPath is null && solved == 0 && !App.IsHeadless)
        {
            MessageBox.Show(
                $"这张卡的 {total} 个扇区没有解出任何密钥。\n\n" +
                "它已经通过全部检查：没有后门、随机数抗 darkside、字典也没有命中——" +
                "属于“无漏洞全加密卡”，离线攻击对它无解。这是卡片本身的结论，不是软件故障。\n\n" +
                "接下来可行的办法：\n" +
                "① 把 PM3 贴到这张卡的真读卡器（门禁/刷卡机）上，用「读卡器攻击」借读卡器换出一把密钥，再回来用「知一求全」级联出全部扇区；\n" +
                "② 如果你已经知道任意一把密钥，直接填进「知一求全」。",
                "卡片无法离线破解",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void ApplyUnlockKeys(IReadOnlyDictionary<int, (string? KeyA, string? KeyB)> keys)
    {
        foreach (var (sector, pair) in keys)
        {
            if (sector < 0 || sector >= Sectors.Count) continue;
            var row = Sectors[sector];
            if (!string.IsNullOrWhiteSpace(pair.KeyA)) row.KeyA = pair.KeyA;
            if (!string.IsNullOrWhiteSpace(pair.KeyB)) row.KeyB = pair.KeyB;
            row.Status = $"{(pair.KeyA?.Length == 12 ? "A" : "-")}{(pair.KeyB?.Length == 12 ? "B" : "-")}";
            if (_loadedDump is not null)
            {
                _loadedDump.SectorKeys[sector] = (row.KeyA, row.KeyB, row.Access);
            }
        }
    }

    private static string StatusText(UnlockStepStatus status) => status switch
    {
        UnlockStepStatus.Running => "运行中",
        UnlockStepStatus.Ok => "完成",
        UnlockStepStatus.Skipped => "跳过",
        UnlockStepStatus.Failed => "失败",
        _ => "待执行"
    };

    private Dictionary<int, (string? KeyA, string? KeyB)> KnownKeyMap()
    {
        var keys = new Dictionary<int, (string?, string?)>();
        for (var i = 0; i < Sectors.Count; i++)
        {
            keys[i] = (Sectors[i].KeyA, Sectors[i].KeyB);
        }
        return keys;
    }

    private List<string> CandidateKeys()
    {
        var keys = new List<string>();
        void Add(string? key)
        {
            var hex = HexUtil.Normalize(key);
            if (hex.Length == 12 && !keys.Contains(hex)) keys.Add(hex);
        }

        // 勾选「临时禁用卡号历史密钥」后跳过这张卡的旧记录，当作全新卡重新破解。
        if (!DisableCardHistoryKeys)
        {
            foreach (var (sector, pair) in DictionaryService.SectorKeysForUid(Uid))
            {
                Add(pair.KeyA);
                Add(pair.KeyB);
            }
        }
        Add(KeyA);
        Add(KeyB);
        Add(CustomKey);
        return keys;
    }

    /// <summary>
    /// 暴力破解：弹窗选生成模式后，按段生成候选密钥（每批一万写入临时字典），
    /// 用 hf mf fchk 分批快速校验。命中进扇区表并经 KeyTableResolved 记入卡号密钥库。
    /// </summary>
    private async Task BruteForce()
    {
        if (!EnsureWrite()) return;
        if (App.IsHeadless) return;
        var dlg = new Views.BruteForceDialog { Owner = Application.Current?.MainWindow };
        if (dlg.ShowDialog() != true || dlg.Plan is null) return;

        var cts = new CancellationTokenSource();
        _unlockCts = cts;
        var dictDir = Path.Combine(Service.ClientDirectory(), "dictionaries");
        Directory.CreateDirectory(dictDir);
        var tempFile = Path.Combine(dictDir, $"proxpocket-brute-{DateTime.Now:yyyyMMddHHmmss}.dic");
        var timer = Stopwatch.StartNew();
        long tried = 0;
        var foundBefore = FoundKeyCount();
        try
        {
            var stop = false;
            foreach (var segment in dlg.Plan)
            {
                foreach (var batch in BruteKeyGenerator.Batches(segment.Factory(), 10000))
                {
                    if (cts.IsCancellationRequested)
                    {
                        stop = true;
                        break;
                    }
                    await File.WriteAllLinesAsync(tempFile, batch, cts.Token);
                    LiveStatus = $"暴力破解：{segment.Name}，已尝试 {tried:N0}/{dlg.TotalKeys:N0} 把…";
                    var result = await Service.FastDictScanAsync(CardSize, tempFile, SkipDefaultKeys, cts.Token, 600);
                    ApplyKeyTable(result.RawText);
                    tried += batch.Count;
                    var found = FoundKeyCount() - foundBefore;
                    LiveStatus = $"暴力破解：{segment.Name}，已尝试 {tried:N0}/{dlg.TotalKeys:N0} 把（用时 {timer.Elapsed:mm\\:ss}），新找到 {found} 把…";
                    Status = LiveStatus;
                }
                if (stop) break;
            }

            var totalFound = FoundKeyCount() - foundBefore;
            LiveStatus = cts.IsCancellationRequested
                ? $"已取消：共尝试 {tried:N0} 把，新找到 {totalFound} 把（已保留在扇区表）。"
                : totalFound > 0
                    ? $"暴力破解完成：共尝试 {tried:N0} 把，用时 {timer.Elapsed:mm\\:ss}，新找到 {totalFound} 把密钥！已填入扇区表，可以点「同步当前卡片」读数据。"
                    : $"暴力破解完成：共尝试 {tried:N0} 把，用时 {timer.Elapsed:mm\\:ss}，一把都没中——这张卡的密钥不在所选规律范围里。可以换个模式再试，或回「一键解析」走漏洞攻击。";
            Status = LiveStatus;
        }
        finally
        {
            _unlockCts = null;
            cts.Dispose();
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { /* 临时文件删不掉就算了 */ }
        }
    }

    private int FoundKeyCount()
    {
        var count = 0;
        foreach (var sector in Sectors)
        {
            if (HexUtil.Normalize(sector.KeyA).Length == 12) count++;
            if (HexUtil.Normalize(sector.KeyB).Length == 12) count++;
        }
        return count;
    }

    private async Task Nested()
    {
        if (!EnsureWrite()) return;
        var result = await Service.NestedAsync(CardSize, NestedInputBlock, UseKeyA, KeyA, NestedTargetBlock, NestedTargetA, CancellationToken.None);
        ApplyKeyTable(result.RawText);
        Status = result.LooksSuccessful ? "Nested 攻击完成。" : "Nested 攻击未成功。";
    }

    private async Task HardNested()
    {
        if (!EnsureWrite()) return;
        var result = await Service.HardNestedAsync(CardSize, NestedInputBlock, UseKeyA, KeyA, NestedTargetBlock, NestedTargetA, KnownTargetKey, CancellationToken.None);
        ApplyKeyTable(result.RawText);
        Status = result.LooksSuccessful ? "HardNested 攻击完成。" : "HardNested 攻击未成功。";
    }

    private async Task Dump()
    {
        ClearCurrentDump();
        var previousFiles = CaptureDumpFiles(Uid);
        var baseName = Path.Combine(Service.OutputDirectory(), HexUtil.SafeFileName(string.IsNullOrWhiteSpace(Uid) ? $"hf-mf-{DateTime.Now:yyyyMMddHHmmss}" : $"hf-mf-{Uid}-{DateTime.Now:yyyyMMddHHmmss}"));
        var commandTimer = Stopwatch.StartNew();
        var result = await Service.DumpMifareAsync(CardSize, baseName, KnownKeyMap(), CancellationToken.None);
        commandTimer.Stop();
        ReloadRecentFiles();
        var produced = FindFreshDumpFile(previousFiles, Uid);
        var parseTimer = Stopwatch.StartNew();
        if (produced is not null)
        {
            LoadFromPath(produced);
        }
        parseTimer.Stop();

        Status = result.LooksSuccessful && produced is not null
            ? $"Dump 完成：{Path.GetFileName(produced)}。{ReadTiming(commandTimer.Elapsed, parseTimer.Elapsed)}"
            : $"Dump 未完成或没找到输出文件，查看底部日志（密钥不对时读不出扇区数据）。{ReadTiming(commandTimer.Elapsed)}";
    }

    /// <summary>
    /// 整卡写入：把当前载入的 dump 逐块写回卡片。目标卡需是默认密钥（FFFFFFFFFFFF）的
    /// 空白/已格式化卡，因为逐块写入用默认密钥认证。勾选「写入 0 扇区」时块 0 一起写：
    /// UID/CUID 克隆卡能写进（即改卡号），普通 M1 写不进会跳过、不影响其他块。
    /// </summary>
    private async Task WriteWholeCard()
    {
        if (!EnsureWrite()) return;
        if (_loadedDump is not { Blocks.Count: > 0 } dump || string.IsNullOrWhiteSpace(CurrentDumpFile) || !File.Exists(CurrentDumpFile))
        {
            Status = "先「载入 dump」或把 dump 文件拖进右侧数据区，再整卡写入。";
            return;
        }
        var question = IncludeBlockZero
            ? "确认整卡写入（含 0 扇区卡号）？目标卡所有数据块和密钥块都会被覆盖。\n\n只有 UID/CUID 克隆卡能写进块 0（卡号）；劣质 CUID 写块 0 可能变砖，确认卡片质量可靠再继续。"
            : "确认整卡写入（跳过 0 扇区）？目标卡所有数据块和密钥块都会被覆盖。\n卡号（块 0）不动；要改卡号请勾选「写入 0 扇区」（仅 UID/CUID 克隆卡可写）。";
        if (App.IsHeadless || MessageBox.Show(question, "写卡确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        // 写块 0 前强制校验卡号 BCC：校验不符的卡写出来读卡器认不到。默认修复 BCC 再写，拒绝则取消写入。
        if (IncludeBlockZero && !CheckBlock0Bcc())
        {
            if (App.IsHeadless)
            {
                FixBlock0Bcc();
            }
            else
            {
                var check = MifareBlock0.Check(dump.Blocks[0]);
                var answer = MessageBox.Show(
                    $"要写入的 dump 卡号与 BCC 校验不符：块 0 第 5 字节是 {check!.ActualBcc:X2}，按卡号 {check.UidPart} 算出应为 {check.ExpectedBcc:X2}。\n\n" +
                    "BCC 写错的卡无法通过防冲突，读卡器认不到卡。\n\n选「是」：先修复 BCC 再写入（推荐）。\n选「否」：取消本次写入。",
                    "卡号 BCC 校验不符", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (answer != MessageBoxResult.Yes)
                {
                    Status = "已取消写入：先修复 BCC 再写。";
                    return;
                }
                FixBlock0Bcc();
            }
        }

        var force = ForceWrite ? " --force" : "";
        var cmds = new List<string>();
        for (var block = IncludeBlockZero ? 0 : 1; block < dump.Blocks.Count; block++)
        {
            cmds.Add($"hf mf wrbl --blk {block} -a -k FFFFFFFFFFFF -d {HexUtil.ToHex(dump.Blocks[block])}{force}");
        }

        // 分批执行，避免单条命令过长（4K 卡 255 块），每批 50 块。
        const int batchSize = 50;
        var ok = true;
        for (var offset = 0; offset < cmds.Count; offset += batchSize)
        {
            var batch = cmds.Skip(offset).Take(batchSize);
            var result = await Service.RunAsync(string.Join("; ", batch), CancellationToken.None, 180);
            ok &= result.LooksSuccessful;
            Status = $"整卡写入中… {Math.Min(offset + batchSize, cmds.Count)}/{cmds.Count} 块";
        }
        var scope = IncludeBlockZero ? "含" : "不含";
        Status = ok
            ? $"整卡写入完成（{scope} 0 扇区）。重新「读卡类型」确认。"
            : "部分块写入失败，查看控制台逐块结果；目标卡不是默认密钥时先「格式化清卡」再写。";
    }

    /// <summary>
    /// 格式化：凡是有密钥（表格里已知）的扇区，数据块清零、密钥重置回默认 FFFFFFFFFFFF。
    /// 跳过卡号块 0 和没有密钥的扇区（认不了证就动不了，跳过并提示）。
    /// </summary>
    private async Task FormatCard()
    {
        if (!EnsureWrite()) return;
        var zeros = new string('0', 32);
        // 出厂 trailer：KeyA FFFFFFFFFFFF + 存取位 FF0780 + GPB 69 + KeyB FFFFFFFFFFFF
        const string trailer = "FFFFFFFFFFFF" + "FF078069" + "FFFFFFFFFFFF";
        var cmds = new List<string>();
        var skipped = 0;
        for (var sector = 0; sector < Sectors.Count; sector++)
        {
            var row = Sectors[sector];
            string? key = null;
            var keyType = "-a";
            if (HexUtil.Normalize(row.KeyA).Length == 12)
            {
                key = HexUtil.Normalize(row.KeyA);
            }
            else if (HexUtil.Normalize(row.KeyB).Length == 12)
            {
                key = HexUtil.Normalize(row.KeyB);
                keyType = "-b";
            }
            if (key is null)
            {
                skipped++;
                continue;
            }
            var blocks = sector < 32 ? 4 : 16;
            var first = sector < 32 ? sector * 4 : 128 + ((sector - 32) * 16);
            for (var b = first; b < first + blocks - 1; b++)
            {
                if (b == 0) continue; // 卡号块不动
                cmds.Add($"hf mf wrbl --blk {b} {keyType} -k {key} -d {zeros}");
            }
            cmds.Add($"hf mf wrbl --blk {first + blocks - 1} {keyType} -k {key} -d {trailer}");
        }
        if (cmds.Count == 0)
        {
            Status = "没有任何已知密钥的扇区，格式化无从下手：先解密或填入密钥。";
            return;
        }
        var sectorsText = skipped > 0 ? $"（{skipped} 个扇区没有密钥，跳过）" : "";
        if (MessageBox.Show($"确认格式化：有密钥的扇区数据块清零、密钥重置为 FFFFFFFFFFFF{sectorsText}。卡号（块 0）不动。",
                "格式化确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }
        var result = await Service.RunAsync(string.Join("; ", cmds), CancellationToken.None, 180);
        Status = result.LooksSuccessful
            ? $"格式化完成{sectorsText}。"
            : "格式化部分失败，查看底部日志。";
    }

    /// <summary>gen1a UID 魔术卡后门改卡号：卡片信息里的 UID 就是新卡号（4 字节）。</summary>
    private async Task SetUid()
    {
        if (!EnsureWrite()) return;
        var uid = HexUtil.Normalize(Uid);
        if (uid.Length != 8)
        {
            Status = "UID 改卡号只支持 4 字节卡号（8 位十六进制），先在「卡片信息」里填好 UID。";
            return;
        }
        if (MessageBox.Show($"确认把卡号改成 {uid}？用的是 gen1a 后门指令（hf mf csetuid），只对 UID 魔术卡有效，其他卡会失败。",
                "改卡号确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }
        var result = await Service.SetMifareUidAsync(uid, CancellationToken.None);
        Status = result.LooksSuccessful
            ? "改卡号完成，重新「读卡类型」确认新卡号。"
            : "改卡号失败（目标卡可能不是 gen1a UID 卡），查看底部日志。";
    }

    private async Task WriteSectorTrailer()
    {
        if (!EnsureWrite()) return;
        if (SelectedSector is null)
        {
            MessageBox.Show("请选择一个扇区。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var block = SelectedSector.TrailerBlock;
        var data = BuildTrailerData(KeyA, SelectedSector.Access, KeyB);
        if (MessageBox.Show($"确认写入扇区 {SelectedSector.Sector} 的 trailer 块 {block}？\n{data}", "写卡确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }
        var result = await Service.WriteMifareBlockAsync(block, false, KeyA, data, ForceWrite, CancellationToken.None);
        Status = result.LooksSuccessful ? $"扇区 {SelectedSector.Sector} trailer 写入完成。" : "扇区 trailer 写入失败。";
    }

    private async Task ReadSelectedBlockAsync()
    {
        if (SelectedSector is null) return;
        var result = await Service.ReadMifareBlockAsync(SelectedSector.TrailerBlock, false, KeyA, CancellationToken.None);
        var data = ExtractHexBlock(result.RawText);
        if (!string.IsNullOrWhiteSpace(data) && data.Length == 32)
        {
            SelectedSector.KeyA = data[..12];
            SelectedSector.Access = data.Substring(12, 8);
            SelectedSector.KeyB = data[20..32];
            SelectedSector.Status = "已读取";
        }
    }

    private async Task Simulate()
    {
        if (!EnsureWrite()) return;
        if (!string.IsNullOrWhiteSpace(CurrentDumpFile) && File.Exists(CurrentDumpFile))
        {
            await Service.LoadEmulatorFromDumpAsync(CurrentDumpFile, CardSize, false, null, CancellationToken.None);
        }
        await Service.SimulateMifareAsync(Uid, CardSize, Atqa, Sak, false, CancellationToken.None);
        Status = "模拟命令已结束或被停止。";
    }

    private void LoadFile()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Dump / 密钥文件|*.bin;*.eml;*.json;*.dump|所有文件|*.*",
            InitialDirectory = Service.OutputDirectory()
        };
        if (dlg.ShowDialog() != true) return;
        LoadFromPath(dlg.FileName);
        CurrentDumpFile = dlg.FileName;
    }

    private void SaveFile()
    {
        if (_loadedDump is not { Blocks.Count: > 0 })
        {
            if (MessageBox.Show(
                    "界面里还没有这张卡的数据块，现在导出只有密钥表，数据块是空的。\n（想连数据一起导出，先点“同步当前卡片”或“读取卡片 dump”。）\n\n还要继续吗？",
                    "没有卡上数据", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                return;
            }
        }

        var dlg = new SaveFileDialog
        {
            Filter = "M1 json（数据+密钥）|*.json|M1 bin|*.bin|文本 dump|*.eml",
            FileName = $"hf-mf-{(string.IsNullOrWhiteSpace(Uid) ? DateTime.Now.ToString("yyyyMMddHHmmss") : Uid)}-dump",
            InitialDirectory = Service.OutputDirectory()
        };
        if (dlg.ShowDialog() != true) return;

        var dump = BuildDumpFromSectors();
        var ext = Path.GetExtension(dlg.FileName).ToLowerInvariant();
        switch (ext)
        {
            case ".json":
                DumpService.SaveMifareJson(dlg.FileName, dump);
                break;
            case ".eml":
                File.WriteAllLines(dlg.FileName, dump.Blocks.Select(b => HexUtil.ToHex(b)));
                break;
            default:
                DumpService.SaveMifareBin(dlg.FileName, dump);
                DumpService.SaveKeyBin(Path.Combine(
                    Path.GetDirectoryName(dlg.FileName) ?? ".",
                    Path.GetFileNameWithoutExtension(dlg.FileName).Replace("-dump", "-key", StringComparison.OrdinalIgnoreCase) + ".bin"), dump);
                break;
        }

        _loadedDump = dump;
        CurrentDumpFile = dlg.FileName;
        RebuildBlockRows(dump);
        UpdateDumpInfo(dump, "已保存");
        Status = $"已保存：{dlg.FileName}";
    }

    private void ReloadRecentFiles()
    {
        RecentFiles.Clear();
        foreach (var file in Service.ListRecentOutputFiles(30))
        {
            RecentFiles.Add(file);
        }
    }

    private Dictionary<string, (long Length, DateTime LastWriteUtc)> CaptureDumpFiles(string? uid)
    {
        var files = GetDumpCandidates(uid);
        var snapshot = new Dictionary<string, (long Length, DateTime LastWriteUtc)>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in files)
        {
            if (!File.Exists(path)) continue;
            var file = new FileInfo(path);
            snapshot[path] = (file.Length, file.LastWriteTimeUtc);
        }
        return snapshot;
    }

    private string? FindFreshDumpFile(
        IReadOnlyDictionary<string, (long Length, DateTime LastWriteUtc)> previousFiles,
        string? uid)
    {
        var freshFiles = new List<string>();
        foreach (var path in GetDumpCandidates(uid))
        {
            if (!File.Exists(path)) continue;
            var file = new FileInfo(path);
            var current = (file.Length, file.LastWriteTimeUtc);
            if (!previousFiles.TryGetValue(path, out var previous) || previous != current)
            {
                freshFiles.Add(path);
            }
        }
        return DumpService.PickDumpFile(freshFiles, uid);
    }

    private IReadOnlyList<string> GetDumpCandidates(string? uid)
    {
        var files = Service.ListRecentOutputFiles(60).ToList();
        if (!string.IsNullOrWhiteSpace(uid))
        {
            files.AddRange(Service.FindCardFiles(uid));
        }
        return files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private void ClearCurrentDump()
    {
        _loadedDump = null;
        CurrentDumpFile = "";
        DumpInfo = "还没有载入这张卡的数据。";
        DumpBlocks.Clear();
        HasBlock0BccProblem = false;
        Block0BccWarning = "";
    }

    /// <summary>校验当前载入 dump 的块 0 卡号 BCC，有问题时置警告并返回 false；没有 dump 时视为正常。</summary>
    private bool CheckBlock0Bcc()
    {
        var check = MifareBlock0.Check(_loadedDump is { Blocks.Count: > 0 } d ? d.Blocks[0] : null);
        if (check is null || check.Ok)
        {
            HasBlock0BccProblem = false;
            Block0BccWarning = "";
            return true;
        }
        HasBlock0BccProblem = true;
        Block0BccWarning = $"卡号 BCC 校验不符：块 0 第 5 字节是 {check.ActualBcc:X2}，按卡号 {check.UidPart} 算出应为 {check.ExpectedBcc:X2}。" +
                           "BCC 错的卡无法通过防冲突，读卡器认不到卡，写入前必须先修复。";
        return false;
    }

    /// <summary>把当前载入 dump 块 0 的 BCC 改成按卡号算出的正确值（内存里修，写卡/保存 dump 时生效）。</summary>
    private void FixBlock0Bcc()
    {
        if (_loadedDump is not { Blocks.Count: > 0 } dump) return;
        var check = MifareBlock0.Check(dump.Blocks[0]);
        if (check is null || check.Ok) return;
        dump.Blocks[0] = MifareBlock0.Fix(dump.Blocks[0]);
        RebuildBlockRows(dump);
        CheckBlock0Bcc();
        Status = $"已修复块 0 的 BCC（{check.ActualBcc:X2} → {check.ExpectedBcc:X2}）。写卡会写入修复后的卡号块；「保存 dump」可存回文件。";
    }

    private void RefreshDictionaries()
    {
        DictionaryFiles.Clear();
        foreach (var file in DictionaryService.EnumerateClientDictionaries(Service.Settings.ClientPath))
        {
            DictionaryFiles.Add(file.Name);
        }
        if (DictionaryFiles.Count == 0)
        {
            DictionaryFiles.Add("mfc_common_keys.dic");
        }
        if (!string.IsNullOrWhiteSpace(DictionaryFileName) && !DictionaryFiles.Contains(DictionaryFileName))
        {
            DictionaryFiles.Insert(0, DictionaryFileName);
        }
    }

    private void LoadFromPath(string path)
    {
        try
        {
            var dump = DumpService.Load(path, "MIFARE");
            if (!string.IsNullOrWhiteSpace(dump.Uid)) Uid = dump.Uid;
            if (!string.IsNullOrWhiteSpace(dump.Atqa)) Atqa = dump.Atqa;
            if (!string.IsNullOrWhiteSpace(dump.Sak)) Sak = dump.Sak;

            RebuildSectors(SectorCount(CardSize));
            foreach (var (sector, keys) in dump.SectorKeys)
            {
                if (sector < 0 || sector >= Sectors.Count)
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(keys.KeyA)) Sectors[sector].KeyA = keys.KeyA;
                if (!string.IsNullOrWhiteSpace(keys.KeyB)) Sectors[sector].KeyB = keys.KeyB;
                if (!string.IsNullOrWhiteSpace(keys.AccessBits)) Sectors[sector].Access = keys.AccessBits;
                Sectors[sector].Status = "文件";
            }

            RebuildBlockRows(dump);
            _loadedDump = dump;
            CurrentDumpFile = path;
            UpdateDumpInfo(dump, "已载入");
            Status = CheckBlock0Bcc()
                ? $"已载入 {Path.GetFileName(path)}"
                : $"已载入 {Path.GetFileName(path)}。{Block0BccWarning}点「修复 BCC」一键修正。";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "载入 dump 失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RebuildBlockRows(CardDumpData dump)
    {
        DumpBlocks.Clear();
        for (var i = 0; i < dump.Blocks.Count; i++)
        {
            var bytes = dump.Blocks[i];
            var trailer = dump.BlockSize == 16 && (i + 1) % 4 == 0;
            var note = $"扇区 {SectorOf(i, dump.Blocks.Count):D2}{(trailer ? " · 密钥块" : string.Empty)}";
            if (i == 0 && dump.BlockSize == 16)
            {
                var bcc = MifareBlock0.Check(bytes);
                if (bcc is { Ok: false })
                {
                    note += $" · ⚠ BCC 应为 {bcc.ExpectedBcc:X2}";
                }
            }
            DumpBlocks.Add(new BlockRow
            {
                Index = i,
                Data = HexUtil.ToHex(bytes),
                Ascii = ToAscii(bytes),
                Note = note
            });
        }
    }

    private void UpdateDumpInfo(CardDumpData dump, string verb)
    {
        var keyNote = dump.SectorKeys.Count == 0
            ? "没有密钥"
            : $"{dump.SectorKeys.Count} 组密钥";
        DumpInfo = $"{verb} {Path.GetFileName(dump.SourcePath)} · UID {Uid} · ATQA {Atqa} · SAK {Sak} · {dump.Blocks.Count} 块 · {keyNote}";
    }

    private static int SectorOf(int block, int blockCount)
    {
        if (blockCount == 256 && block >= 128)
        {
            return 32 + (block - 128) / 16;
        }

        return block / 4;
    }

    private static string ToAscii(byte[] bytes)
        => new(bytes.Select(b => b is >= 0x20 and <= 0x7E ? (char)b : '.').ToArray());

    private void ApplyKeyTable(string output)
    {
        var found = MifareKeyTableParser.Parse(output);
        foreach (var key in found)
        {
            if (key.Sector < 0 || key.Sector >= Sectors.Count) continue;
            var row = Sectors[key.Sector];
            if (!string.IsNullOrWhiteSpace(key.KeyA)) row.KeyA = key.KeyA;
            if (!string.IsNullOrWhiteSpace(key.KeyB)) row.KeyB = key.KeyB;
            row.Status = $"{(key.ResultA > 0 ? "A" : "-")}{(key.ResultB > 0 ? "B" : "-")}";
            if (_loadedDump is not null)
            {
                _loadedDump.SectorKeys[key.Sector] = (row.KeyA, row.KeyB, row.Access);
            }
        }

        if (found.Count > 0)
        {
            KeyTableResolved?.Invoke(this, new KeyTableEventArgs(Uid, output));
        }
    }

    private CardDumpData BuildDumpFromSectors()
    {
        var dump = new CardDumpData { Protocol = "MIFARE", Uid = Uid, Atqa = Atqa, Sak = Sak, SourcePath = CurrentDumpFile };
        var source = _loadedDump;
        var keepRealBlocks = source is { Blocks.Count: > 0 } && source.BlockSize == 16;
        for (var i = 0; i < Sectors.Count; i++)
        {
            for (var b = 0; b < 3; b++)
            {
                var blockIndex = (i * 4) + b;
                if (keepRealBlocks && blockIndex < source!.Blocks.Count)
                {
                    dump.Blocks.Add([.. source.Blocks[blockIndex]]);
                }
                else
                {
                    dump.Blocks.Add(new byte[16]);
                }
            }

            dump.Blocks.Add(HexUtil.ToBytes(BuildTrailerData(Sectors[i].KeyA, HexUtil.Normalize(Sectors[i].Access, 4), Sectors[i].KeyB)));
            dump.SectorKeys[i] = (Sectors[i].KeyA, Sectors[i].KeyB, Sectors[i].Access);
        }
        return dump;
    }

    private void RebuildSectors(int sectorCount)
    {
        Sectors.Clear();
        for (var i = 0; i < sectorCount; i++)
        {
            Sectors.Add(new MifareSectorRow
            {
                Sector = i,
                TrailerBlock = (i * 4) + 3,
                KeyA = i == 0 ? "FFFFFFFFFFFF" : "",
                KeyB = i == 0 ? "FF078069" : "",
                Access = i == 0 ? "FF078069" : "FF078069",
                Status = i == 0 ? "默认" : ""
            });
        }
        SelectedSector = Sectors.FirstOrDefault();
    }

    private static int SectorCount(string size) => size.Trim().ToLowerInvariant() switch
    {
        "mini" => 5,
        "2k" => 32,
        "4k" => 40,
        _ => 16
    };

    private static string BuildTrailerData(string keyA, string access, string keyB)
    {
        var a = HexUtil.Normalize(keyA, 6);
        if (a.Length != 12) a = "FFFFFFFFFFFF";
        var acc = HexUtil.Normalize(access, 4);
        if (acc.Length != 8) acc = "FF078069";
        var b = HexUtil.Normalize(keyB, 6);
        if (b.Length != 12) b = "FFFFFFFFFFFF";
        return a + acc + b;
    }

    private static string? ExtractHexBlock(string text)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length >= 32).ToList();
        foreach (var line in lines)
        {
            var hex = HexUtil.Normalize(line);
            if (hex.Length >= 32) return hex[^32..];
        }
        return null;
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

public sealed record KeyTableEventArgs(string Uid, string Output);

/// <summary>「解密步骤」面板的一行：名称 / 状态 / 说明 / 用时。</summary>
public sealed class UnlockStepRow : ProxPocket.Core.Common.ObservableObject
{
    private string _status = "待执行";
    private string _detail = "";
    private string _seconds = "";

    public required string Name { get; init; }
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public string Detail { get => _detail; set => SetProperty(ref _detail, value); }
    public string Seconds { get => _seconds; set => SetProperty(ref _seconds, value); }
}

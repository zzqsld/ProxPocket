using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;
using ProxPocket.Core.Transport;

namespace ProxPocket.App.ViewModels;

public sealed class LowFrequencyViewModel : PageViewModelBase
{
    private string _password = "";
    private string _newPassword = "";
    private string _bruteStart = "00000000";
    private string _bruteEnd = "0000FFFF";
    private string _emId = "";
    private string _clockText = "32";
    private string _target = "T55xx";
    private string _detected = "未检测";
    private string _targetBlock = "0";
    private string _blockData = "";
    private string _status = "低频：T55xx / EM4100 命令按 v4.23346 客户端语法拼装。";
    private bool _page1;
    private bool _allDownlink;
    private string _flowStatus = "把旧门禁卡放在低频天线（大线圈）上，点「一键读取」。复制流程：读旧卡 → 换 T5577 白卡 → 一键写入，两步搞定。";
    private ReadCardKind _readKind = ReadCardKind.None;

    private enum ReadCardKind { None, Em4100, T55, Other }

    public LowFrequencyViewModel(Pm3Service service) : base(service)
    {
        for (var i = 0; i < 8; i++)
        {
            Blocks.Add(new BlockRow { Index = i });
        }

        SearchCommand = new AsyncRelayCommand(() => Search());
        OneClickReadCommand = new AsyncRelayCommand(() => OneClickRead());
        OneClickWriteCommand = new AsyncRelayCommand(() => OneClickWrite());
        DetectCommand = new AsyncRelayCommand(() => Detect());
        InfoCommand = new AsyncRelayCommand(() => Info());
        ReadBlockCommand = new AsyncRelayCommand(() => ReadBlock());
        WriteBlockCommand = new AsyncRelayCommand(() => WriteBlock());
        WriteAllCommand = new AsyncRelayCommand(() => WriteAll());
        DumpCommand = new AsyncRelayCommand(() => Dump());
        RestoreCommand = new AsyncRelayCommand(() => Restore());
        WipeCommand = new AsyncRelayCommand(() => Wipe());
        ChkPwdsCommand = new AsyncRelayCommand(() => ChkPwds());
        BruteForceCommand = new AsyncRelayCommand(() => BruteForce());
        RecoverPwCommand = new AsyncRelayCommand(() => RecoverPw());
        ProtectCommand = new AsyncRelayCommand(() => Protect());
        UnlockCommand = new AsyncRelayCommand(() => Unlock());
        SniffCommand = new AsyncRelayCommand(() => Sniff());
        CloneEmCommand = new AsyncRelayCommand(() => CloneEm());
        SimEmCommand = new AsyncRelayCommand(() => SimEm());
        RefreshFilesCommand = new RelayCommand(_ => RefreshFiles());
    }

    public override string Title => "低频卡片";

    public string Password { get => _password; set => SetProperty(ref _password, value); }
    public string NewPassword { get => _newPassword; set => SetProperty(ref _newPassword, value); }
    public string BruteStart { get => _bruteStart; set => SetProperty(ref _bruteStart, value); }
    public string BruteEnd { get => _bruteEnd; set => SetProperty(ref _bruteEnd, value); }
    public string EmId { get => _emId; set => SetProperty(ref _emId, value); }
    public string ClockText { get => _clockText; set => SetProperty(ref _clockText, value); }
    public string Target { get => _target; set => SetProperty(ref _target, value); }
    public string Detected { get => _detected; set => SetProperty(ref _detected, value); }
    public string TargetBlock { get => _targetBlock; set => SetProperty(ref _targetBlock, value); }
    public string BlockData { get => _blockData; set => SetProperty(ref _blockData, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public bool Page1 { get => _page1; set => SetProperty(ref _page1, value); }
    public bool AllDownlink { get => _allDownlink; set => SetProperty(ref _allDownlink, value); }
    /// <summary>一键复制流程的实时步骤提示（蓝字）：现在该做什么、下一步做什么。</summary>
    public string FlowStatus { get => _flowStatus; set => SetProperty(ref _flowStatus, value); }

    public ObservableCollection<BlockRow> Blocks { get; } = [];
    public ObservableCollection<string> RecentFiles { get; } = [];
    public IReadOnlyList<string> Targets { get; } = ["T55xx", "Q5", "EM", "HitagS", "HitagU"];

    public AsyncRelayCommand SearchCommand { get; }
    public AsyncRelayCommand OneClickReadCommand { get; }
    public AsyncRelayCommand OneClickWriteCommand { get; }
    public AsyncRelayCommand DetectCommand { get; }
    public AsyncRelayCommand InfoCommand { get; }
    public AsyncRelayCommand ReadBlockCommand { get; }
    public AsyncRelayCommand WriteBlockCommand { get; }
    public AsyncRelayCommand WriteAllCommand { get; }
    public AsyncRelayCommand DumpCommand { get; }
    public AsyncRelayCommand RestoreCommand { get; }
    public AsyncRelayCommand WipeCommand { get; }
    public AsyncRelayCommand ChkPwdsCommand { get; }
    public AsyncRelayCommand BruteForceCommand { get; }
    public AsyncRelayCommand RecoverPwCommand { get; }
    public AsyncRelayCommand ProtectCommand { get; }
    public AsyncRelayCommand UnlockCommand { get; }
    public AsyncRelayCommand SniffCommand { get; }
    public AsyncRelayCommand CloneEmCommand { get; }
    public AsyncRelayCommand SimEmCommand { get; }
    public RelayCommand RefreshFilesCommand { get; }

    private async Task Search()
    {
        var result = await Service.SearchLfAsync(CancellationToken.None);
        Detected = FirstLine(result.RawText, "ID") ?? Detected;
        Status = result.LooksSuccessful ? "lf search 执行完成，查看控制台识别结果。" : "lf search 未识别到标签。";
    }

    /// <summary>
    /// 一键复制第 1 步：读旧卡。lf search 识别卡型后翻译成大白话，
    /// 能一键复制的（EM4100）自动填好卡号，并提示换上 T5577 白卡点一键写入。
    /// </summary>
    private async Task OneClickRead()
    {
        FlowStatus = "正在读卡：保持卡片贴在低频天线上，别动…";
        _readKind = ReadCardKind.None;
        var result = await Service.SearchLfAsync(CancellationToken.None);
        var clean = Pm3OutputParser.StripAnsi(result.RawText);

        var em = System.Text.RegularExpressions.Regex.Match(clean, @"EM 410x\s+(?:XL\s+)?ID\s*(?:found\s*)?(?:[_GREEN_]*|\x01)?\(?([0-9A-Fa-f]{10})\)?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!em.Success)
        {
            em = System.Text.RegularExpressions.Regex.Match(clean, @"EM 410x.*?([0-9A-Fa-f]{10})", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
        }

        if (em.Success)
        {
            var id = em.Groups[1].Value.ToUpperInvariant();
            EmId = id;
            _readKind = ReadCardKind.Em4100;
            Detected = $"识别到：EM4100 门禁 ID 卡（最常见的老式门禁扣卡），卡号 {id}";
            FlowStatus = "读到了！这种卡只存一个卡号，复制就是抄卡号。现在把旧卡拿开、换上 T5577 白卡（可重复擦写的空白卡），然后点「一键写入」。";
            Status = $"EM4100 卡号 {id} 已读出，可以直接写入 T5577 白卡。";
            return;
        }

        if (clean.Contains("T55", StringComparison.OrdinalIgnoreCase))
        {
            _readKind = ReadCardKind.T55;
            Detected = "识别到：T5577 / T55xx（这本身就是复制用的空白卡）";
            FlowStatus = "这张已经是 T5577 白卡了，不是要复制的旧卡。请把旧门禁卡放上去再点「一键读取」。";
            Status = "识别到 T5577 白卡本身。";
            return;
        }

        var found = System.Text.RegularExpressions.Regex.Match(clean, @"Valid\s+(.+?)\s+found", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (found.Success)
        {
            _readKind = ReadCardKind.Other;
            Detected = $"识别到：{found.Groups[1].Value}（暂不支持一键复制）";
            FlowStatus = "这种卡目前不在一键复制列表里（只支持 EM4100）。可以用下面的高级工具手动操作，或在「命令行」页执行对应命令。";
            Status = $"识别到 {found.Groups[1].Value}，一键复制暂不支持。";
            return;
        }

        Detected = "没识别到卡";
        FlowStatus = "没读到卡。把卡平贴在低频天线（大线圈）正中央再试一次，天线附近别放手机等金属物；仍读不到就换下面的「检测 5577」再试。";
        Status = "lf search 未识别到标签。";
    }

    /// <summary>
    /// 一键复制第 2 步：把刚读到的卡号写入 T5577 白卡。
    /// 时钟按 EM4100 标准 RF/64，老白卡不认再去高级工具里换 RF/32。
    /// </summary>
    private async Task OneClickWrite()
    {
        if (!EnsureWrite()) return;
        if (_readKind != ReadCardKind.Em4100 || string.IsNullOrWhiteSpace(EmId))
        {
            FlowStatus = "还没有可写入的卡号：先点「一键读取」并读出 EM4100 卡号。";
            return;
        }
        if (!Confirm($"确认把 EM4100 卡号 {EmId} 写入 T5577 白卡？（白卡上原有内容会被覆盖）", "写卡确认"))
        {
            return;
        }
        FlowStatus = "正在写入白卡，保持卡片贴在天线上…";
        var result = await Service.CloneEm4100Async(EmId, 64, "T55xx", CancellationToken.None);
        if (result.LooksSuccessful)
        {
            FlowStatus = "完成！白卡现在和旧卡一模一样，拿去门禁处试刷一次。刷不开的话：把白卡再放回天线，点「一键读取」验证卡号是否一致。";
            Status = $"卡号 {EmId} 已写入 T5577 白卡。";
        }
        else
        {
            FlowStatus = "写入失败。检查：放的是不是 T5577 白卡（不能是普通 ID 卡）、卡片有没有贴紧天线；带密码的白卡要在下面密码工具里先填密码再写。";
            Status = "写入失败，查看底部日志。";
        }
    }

    private async Task Detect()
    {
        var result = await Service.T55DetectAsync(NormalizedPassword(), AllDownlink, CancellationToken.None);
        var pad = FirstLine(result.RawText, "Pad") ?? FirstLine(result.RawText, "Device");
        Detected = result.LooksSuccessful ? pad ?? "T55xx 已检测到" : "未检测到 T55xx";
        Status = result.LooksSuccessful ? "T55xx detect 完成。" : "T55xx detect 失败：放低标签后重试。";
    }

    /// <summary>读配置块并解释（调制方式、速率、是否带密码），排查“读不动”时先看这里。</summary>
    private async Task Info()
    {
        var result = await Service.T55InfoAsync(NormalizedPassword(), CancellationToken.None);
        Status = result.LooksSuccessful ? "配置读取完成，详情见控制台输出。" : "读配置失败：确认放的是 T55xx 白卡，必要时先「检测 5577」。";
    }

    private async Task ReadBlock()
    {
        if (!int.TryParse(TargetBlock, out var block))
        {
            Status = "块号需要是数字。";
            return;
        }
        var result = await Service.ReadT55BlockAsync(block, Page1, NormalizedPassword(), CancellationToken.None);
        var data = ExtractWord(result.RawText);
        if (data is not null)
        {
            BlockData = data;
            if (block >= 0 && block < Blocks.Count)
            {
                Blocks[block].Data = data;
            }
        }
        Status = data is null ? $"读取块 {block} 失败。" : $"块 {block}：{data}";
    }

    private async Task WriteBlock()
    {
        if (!EnsureWrite()) return;
        if (!int.TryParse(TargetBlock, out var block))
        {
            Status = "块号需要是数字。";
            return;
        }
        if (!Confirm($"确认写入 T55xx 块 {block}？\n{HexUtil.Normalize(BlockData, 4)}", "写卡确认"))
        {
            return;
        }
        var result = await Service.WriteT55BlockAsync(block, Page1, BlockData, NormalizedPassword(), CancellationToken.None);
        Status = result.LooksSuccessful ? $"块 {block} 写入并校验完成。" : $"块 {block} 写入失败。";
    }

    private async Task WriteAll()
    {
        if (!EnsureWrite()) return;
        if (!Confirm("确认把表格中所有非空块写入标签？写错块 0 可能把标签锁死。", "写卡确认"))
        {
            return;
        }
        for (var i = 0; i < Blocks.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(Blocks[i].Data)) continue;
            var result = await Service.WriteT55BlockAsync(i, Page1, Blocks[i].Data, NormalizedPassword(), CancellationToken.None);
            Blocks[i].Lock = result.LooksSuccessful ? "OK" : "FAIL";
        }
        Status = "批量写入结束，逐块结果见表格右侧。";
    }

    /// <summary>保存整张卡数据到文件（bin/json），文件名按时间自动生成，下面列表能找回。</summary>
    private async Task Dump()
    {
        var baseName = Path.Combine(Service.OutputDirectory(), HexUtil.SafeFileName($"lf-t5-{DateTime.Now:yyyyMMddHHmmss}"));
        var result = await Service.DumpT55Async(baseName, NormalizedPassword(), CancellationToken.None);
        FillBlocksFromDump(result.RawText);
        RefreshFiles();
        Status = result.LooksSuccessful ? "T55xx 数据已保存到文件（见右侧最近文件列表）。" : "T55xx dump 未完成。";
    }

    /// <summary>从 dump 文件（bin/eml/json）把数据写回卡片，即“载入卡片数据”。</summary>
    private async Task Restore()
    {
        if (!EnsureWrite()) return;
        if (App.IsHeadless) return;
        var dialog = new OpenFileDialog
        {
            Title = "选择要载入的 T55xx dump 文件",
            Filter = "T55xx dump (*.bin;*.json;*.eml)|*.bin;*.json;*.eml|所有文件 (*.*)|*.*",
            InitialDirectory = Service.OutputDirectory()
        };
        if (dialog.ShowDialog() != true) return;
        if (!Confirm($"确认把 {Path.GetFileName(dialog.FileName)} 写回卡片？卡片现有内容会被覆盖。", "写卡确认"))
        {
            return;
        }
        var result = await Service.RestoreT55Async(dialog.FileName, NormalizedPassword(), CancellationToken.None);
        Status = result.LooksSuccessful ? "载入完成，数据已写回卡片。" : "载入失败：文件必须是 48 字节的 T55xx dump（12 块 × 4 字节）。";
    }

    private async Task Wipe()
    {
        if (!EnsureWrite()) return;
        if (!Confirm("确认擦除标签？这会清空 T55xx 全部数据块并恢复默认配置。", "危险操作确认"))
        {
            return;
        }
        var result = await Service.WipeT55Async(NormalizedPassword(), CancellationToken.None);
        foreach (var row in Blocks)
        {
            row.Data = "";
            row.Lock = "";
        }
        Status = result.LooksSuccessful ? "T55xx 擦除完成，已恢复默认配置。" : "T55xx 擦除失败。";
    }

    /// <summary>用客户端自带字典挨个试密码。对没密码的卡尝试密码可能锁卡，先确认卡确实带密码。</summary>
    private async Task ChkPwds()
    {
        if (!Confirm("用字典逐个尝试密码。警告：对没有密码的卡尝试密码可能把它锁死，确认这张卡确实带密码再继续。", "风险提示"))
        {
            return;
        }
        var result = await Service.ChkT55PasswordsAsync(CancellationToken.None);
        var found = System.Text.RegularExpressions.Regex.Match(Pm3OutputParser.StripAnsi(result.RawText), @"found valid password \[\s*([0-9A-Fa-f]{8})\s*\]");
        if (found.Success)
        {
            Password = found.Groups[1].Value.ToUpperInvariant();
            Status = $"找到密码 {Password}，已自动填入密码框，之后读/写/擦都会带上它。";
        }
        else
        {
            Status = result.LooksSuccessful ? "字典跑完没找到密码，可以试「爆破密码」或「修复乱码密码」。" : "密码扫描出错，查看控制台。";
        }
    }

    /// <summary>按范围爆破密码，比如 00000000-0000FFFF 约 6 万个组合，很慢，只在小范围用。</summary>
    private async Task BruteForce()
    {
        var start = HexUtil.Normalize(BruteStart, 4);
        var end = HexUtil.Normalize(BruteEnd, 4);
        if (!Confirm($"确认在 {start} ~ {end} 范围内爆破密码？范围大时会非常慢；对没密码的卡尝试密码可能锁卡。", "风险提示"))
        {
            return;
        }
        var result = await Service.BruteForceT55Async(start, end, CancellationToken.None);
        var found = System.Text.RegularExpressions.Regex.Match(Pm3OutputParser.StripAnsi(result.RawText), @"password\s*[:[]\s*([0-9A-Fa-f]{8})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (found.Success)
        {
            Password = found.Groups[1].Value.ToUpperInvariant();
            Status = $"爆破成功，密码 {Password} 已填入密码框。";
        }
        else
        {
            Status = result.LooksSuccessful ? "范围内没找到密码。" : "爆破出错，查看控制台。";
        }
    }

    /// <summary>修复被写卡器写乱的密码：在已知/基准密码基础上逐位翻转尝试。</summary>
    private async Task RecoverPw()
    {
        if (!Confirm("尝试修复乱码密码（在基准密码上逐位翻转）。基准密码留空则用常见默认值 51243648。对没密码的卡操作可能锁卡。", "风险提示"))
        {
            return;
        }
        var result = await Service.RecoverPwT55Async(NormalizedPassword(), CancellationToken.None);
        var found = System.Text.RegularExpressions.Regex.Match(Pm3OutputParser.StripAnsi(result.RawText), @"([0-9A-Fa-f]{8})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Status = result.LooksSuccessful ? "修复流程结束，结果见控制台；找到密码后手动填入密码框。" : "修复出错，查看控制台。";
    }

    /// <summary>给白卡设置/更换密码：写块 7 + 置配置块密码位，之后读/写/擦都要带密码。</summary>
    private async Task Protect()
    {
        if (!EnsureWrite()) return;
        var newPwd = HexUtil.Normalize(NewPassword, 4);
        if (newPwd.Length != 8)
        {
            Status = "新密码需要 8 位十六进制（4 字节）。";
            return;
        }
        if (!Confirm($"确认给卡片设置密码 {newPwd}？设置后这张卡读、写、擦除都要先在密码框填对密码。", "锁卡确认"))
        {
            return;
        }
        var oldPwd = NormalizedPassword();
        var result = await Service.ProtectT55Async(oldPwd, newPwd, CancellationToken.None);
        if (result.LooksSuccessful)
        {
            Password = newPwd;
            NewPassword = "";
            Status = $"密码 {newPwd} 设置成功并已填入密码框。";
        }
        else
        {
            Status = "设置密码失败：先「检测 5577」，卡已带密码时在旧密码框填对再试。";
        }
    }

    /// <summary>清除密码：用当前密码读出配置块、清掉密码位再写回，卡恢复成无密码状态。</summary>
    private async Task Unlock()
    {
        if (!EnsureWrite()) return;
        var pwd = NormalizedPassword();
        if (pwd is null)
        {
            Status = "清除密码需要先在密码框填当前密码。";
            return;
        }
        var read = await Service.ReadT55BlockAsync(0, false, pwd, CancellationToken.None);
        var word = ExtractWord(read.RawText);
        if (word is null || !uint.TryParse(word, System.Globalization.NumberStyles.HexNumber, null, out var block0))
        {
            Status = "读配置块失败：密码不对，或这张卡不是 T55xx。";
            return;
        }
        var cleared = block0 & ~0x10u; // 密码位是配置块第 4 位（t55xxProtect 里 block0 &= ~(1 << 4)）
        if (cleared == block0)
        {
            Status = "配置块上本来就没有密码位，这张卡可能没设密码。";
            return;
        }
        if (!Confirm($"确认清除密码？配置块 {block0:X8} → {cleared:X8}，写回后卡片恢复无密码状态。", "解锁确认"))
        {
            return;
        }
        var write = await Service.WriteT55BlockAsync(0, false, cleared.ToString("X8"), pwd, CancellationToken.None);
        Status = write.LooksSuccessful ? "密码已清除，卡片恢复无密码状态。" : "写回配置块失败，查看控制台。";
    }

    /// <summary>嗅探写卡器对 T55xx 发的命令并解码，能抓到写卡器用的密码/数据。把天线贴近写卡器和卡之间。</summary>
    private async Task Sniff()
    {
        Status = "开始嗅探：把 Proxmark3 天线贴近写卡器和 T55xx 卡之间，然后在写卡器上执行写卡…";
        var result = await Service.SniffT55Async(CancellationToken.None);
        Status = result.LooksSuccessful ? "嗅探解码完成，命令、密码和数据见控制台输出。" : "嗅探没有解出有效命令，调整天线位置再试。";
    }

    private async Task CloneEm()
    {
        if (!EnsureWrite()) return;
        if (string.IsNullOrWhiteSpace(EmId))
        {
            Status = "请填写 10 位 EM4100 卡号。";
            return;
        }
        if (!int.TryParse(ClockText, out var clock))
        {
            clock = 32;
        }
        if (!Confirm($"确认把 EM4100 卡号 {EmId} 克隆到 {Target}（时钟 {clock}）？", "写卡确认"))
        {
            return;
        }
        var result = await Service.CloneEm4100Async(EmId, clock, Target, CancellationToken.None);
        Status = result.LooksSuccessful ? "EM4100 克隆命令执行完成。" : "EM4100 克隆失败，查看控制台。";
    }

    private async Task SimEm()
    {
        var result = await Service.RunAsync($"lf em 410x sim {(string.IsNullOrWhiteSpace(EmId) ? "" : HexUtil.Normalize(EmId, 5))}".Trim(),
            CancellationToken.None, timeoutSeconds: 0, keepStdinOpen: true);
        Status = "EM4100 模拟已结束或被停止。";
    }

    private void RefreshFiles()
    {
        RecentFiles.Clear();
        var dir = Service.OutputDirectory();
        if (!Directory.Exists(dir)) return;
        foreach (var file in Directory.EnumerateFiles(dir, "lf-*", SearchOption.AllDirectories)
                     .OrderByDescending(File.GetLastWriteTime).Take(40))
        {
            RecentFiles.Add(file);
        }
    }

    /// <summary>dump 输出的块行格式「 00 | 000880E0 | 二进制 | ascii」，解析后填右侧表格（只取 Page 0 的 0-7 块）。</summary>
    private void FillBlocksFromDump(string rawText)
    {
        var clean = Pm3OutputParser.StripAnsi(rawText);
        var inPage1 = false;
        foreach (var line in clean.Split('\n'))
        {
            if (line.Contains("Page 1", StringComparison.OrdinalIgnoreCase))
            {
                inPage1 = true;
                continue;
            }
            if (line.Contains("Page 0", StringComparison.OrdinalIgnoreCase))
            {
                inPage1 = false;
                continue;
            }
            if (inPage1) continue;
            var match = System.Text.RegularExpressions.Regex.Match(line.Trim(), @"^(\d{1,2})\s*\|\s*([0-9A-Fa-f]{8})\s*\|");
            if (match.Success && int.TryParse(match.Groups[1].Value, out var index) && index >= 0 && index < Blocks.Count)
            {
                Blocks[index].Data = match.Groups[2].Value.ToUpperInvariant();
            }
        }
    }

    /// <summary>密码框内容规整成 8 位十六进制；空 = 不带密码，非法 = null 并提示。</summary>
    private string? NormalizedPassword()
    {
        if (string.IsNullOrWhiteSpace(Password)) return null;
        var normalized = HexUtil.Normalize(Password, 4);
        return normalized.Length == 8 ? normalized : null;
    }

    private static string? FirstLine(string text, string needle)
    {
        foreach (var line in text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            if (line.Contains(needle, StringComparison.OrdinalIgnoreCase)) return line;
        }
        return null;
    }

    private static string? ExtractWord(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            var hex = HexUtil.Normalize(line);
            if (hex.Length >= 8 && hex.All(Uri.IsHexDigit)) return hex[^8..];
        }
        return null;
    }

    private bool EnsureWrite()
    {
        if (Service.Settings.AllowWriteCommands)
        {
            return true;
        }
        if (!App.IsHeadless)
        {
            MessageBox.Show("写入命令已在设备页关闭。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        return false;
    }

    private static bool Confirm(string message, string title)
    {
        if (App.IsHeadless) return false;
        return MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
    }
}

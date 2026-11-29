using System.IO.Ports;
using ProxPocket.Core.Models;
using ProxPocket.Core.Transport;

namespace ProxPocket.Core.Services;

public sealed class Pm3Service : IDisposable
{
    private DateTime _lastCommandStartedAt = DateTime.MinValue;
    private string _clientVersion = "unknown";
    private bool _buffering;
    private readonly List<LogLine> _logBuffer = [];

    public Pm3Service()
    {
        Settings = DictionaryService.LoadSettings() ?? DefaultSettings();
        Transport = new CliTransport(() => Settings);
        HookTransport();
    }

    public Pm3Settings Settings { get; set; }
    public IPm3Transport Transport { get; private set; }
    public DeviceInfo? Device { get; private set; }
    public CardInfo? Card { get; private set; }
    public bool Busy { get; private set; }
    public bool Connected => Transport.IsOpen;
    public string ClientVersion => _clientVersion;

    public event EventHandler<LogLine>? LogReceived;
    public event EventHandler? StateChanged;

    public static Pm3Settings DefaultSettings()
    {
        var candidate = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "client-v4.23346", "proxmark3.exe"));
        if (!File.Exists(candidate))
        {
            candidate = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "client-v4.23346", "proxmark3.exe"));
        }
        if (!File.Exists(candidate))
        {
            candidate = @"D:\ProxPocket\client-v4.23346\proxmark3.exe";
        }

        return new Pm3Settings(candidate, FirstPort());
    }

    public static IReadOnlyList<string> ListPorts()
    {
        try
        {
            return SerialPort.GetPortNames().OrderBy(p => p).ToList();
        }
        catch
        {
            return [];
        }
    }

    public void SetTransport(IPm3Transport transport)
    {
        if (ReferenceEquals(Transport, transport)) return;
        UnhookTransport();
        Transport = transport;
        HookTransport();
        RaiseState();
    }

    public async Task<Pm3CommandResult> ProbeClientAsync(CancellationToken token)
    {
        StartBuffering();
        var result = await RunInternalAsync("客户端探测", async ct =>
        {
            Pm3CommandResult inner;
            if (Transport is CliTransport cli)
            {
                inner = await cli.RunArgumentsAsync("client version", ["--incognito", "-v"], ct, 15);
            }
            else
            {
                inner = await Transport.RunAsync("hw version", ct, 15);
            }

            _clientVersion = DeviceInfoParser.ParseClientVersion(inner.RawText).ClientVersion;
            return inner;
        }, token);

        FlushBuffering(result.LooksSuccessful && !Settings.VerboseConnectOutput,
            new LogLine($"[+] 客户端 {_clientVersion} 就绪", Pm3OutputKind.Success, DateTime.Now));
        return result;
    }

    public Task<Pm3CommandResult> ConnectAsync(CancellationToken token)
    {
        return ConnectAsync(token, quietFailures: false);
    }

    public async Task<Pm3CommandResult> ConnectAsync(CancellationToken token, bool quietFailures, bool waitForPort = false)
    {
        var port = Settings.Port;
        StartBuffering();
        var result = await RunInternalAsync($"connect {port}", async ct =>
        {
            var inner = await Transport.ConnectProbeAsync(ct, waitForPort);
            Device = inner.LooksSuccessful ? DeviceInfoParser.ParseHwVersion(inner.RawText, _clientVersion) : null;
            return inner;
        }, token);

        LogLine? summary = result.LooksSuccessful
            ? new LogLine($"[+] 已连接 {port} · {Device?.Summary ?? "设备信息未解析"}", Pm3OutputKind.Success, DateTime.Now)
            : quietFailures
                ? new LogLine($"[-] {port} 未响应", Pm3OutputKind.Warning, DateTime.Now)
                : null;

        FlushBuffering((result.LooksSuccessful || quietFailures) && !Settings.VerboseConnectOutput, summary);
        return result;
    }

    /// <summary>逐个串口试 hw version，命中即停；命中的串口会写回设置。</summary>
    public async Task<Pm3CommandResult> AutoConnectAsync(CancellationToken token)
    {
        var ports = ListPorts().ToList();
        if (ports.Count == 0)
        {
            RaiseLog(new LogLine("[-] 没有发现任何串口，插上设备后点“重新连接”。", Pm3OutputKind.Warning, DateTime.Now));
            return new Pm3CommandResult("auto connect", -1, false, []);
        }

        var ordered = ports
            .OrderBy(p => string.Equals(p, Settings.Port, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(p => p.Length)
            .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        RaiseLog(new LogLine($"[=] 扫描 {ordered.Count} 个串口：{string.Join("、", ordered)}", Pm3OutputKind.Info, DateTime.Now));

        Pm3CommandResult last = new("auto connect", -1, false, []);
        foreach (var port in ordered)
        {
            if (token.IsCancellationRequested) break;
            // 扫描期间用户可能已手动连上（比如手动点了「重新连接」），立刻收手，
            // 否则继续探测别的端口（尤其是同一台设备的蓝牙 SPP 口）会把已建立的会话搅断。
            if (Connected)
            {
                RaiseLog(new LogLine("[=] 检测到已有连接，自动扫描提前结束。", Pm3OutputKind.Info, DateTime.Now));
                return new Pm3CommandResult("auto connect", 0, true, []);
            }
            Settings = Settings with { Port = port };
            using var portCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            portCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(Settings.TimeoutSeconds, 8, 20)));
            last = await ConnectAsync(portCts.Token, quietFailures: true);
            if (last.LooksSuccessful)
            {
                SaveSettings();
                return last;
            }
        }

        // 蓝牙口补扫：手机刚断开时模块还没释放，RFCOMM 要等几秒才能重连；
        // 只对蓝牙口带 -w 重试（每个最长 20 秒），普通串口失败即终，不会拖慢扫描。
        var btPorts = ordered.Where(BluetoothPortDetector.IsBluetoothPort).ToList();
        if (btPorts.Count > 0 && !token.IsCancellationRequested && !Connected)
        {
            RaiseLog(new LogLine($"[=] 蓝牙端口二次扫描（模块释放需要时间）：{string.Join("、", btPorts)}", Pm3OutputKind.Info, DateTime.Now));
            foreach (var port in btPorts)
            {
                if (token.IsCancellationRequested) break;
                if (Connected)
                {
                    RaiseLog(new LogLine("[=] 检测到已有连接，自动扫描提前结束。", Pm3OutputKind.Info, DateTime.Now));
                    return new Pm3CommandResult("auto connect", 0, true, []);
                }
                Settings = Settings with { Port = port };
                using var portCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                portCts.CancelAfter(TimeSpan.FromSeconds(30));
                last = await ConnectAsync(portCts.Token, quietFailures: true, waitForPort: true);
                if (last.LooksSuccessful)
                {
                    SaveSettings();
                    return last;
                }
            }
        }

        Settings = Settings with { Port = ordered[0] };
        SaveSettings();
        if (!last.LooksSuccessful)
        {
            RaiseLog(new LogLine("[-] 所有串口都没连上，检查数据线（很多线只能充电）和串口是否被占用。", Pm3OutputKind.Error, DateTime.Now));
        }
        return last;
    }

    public Task<Pm3CommandResult> RunAsync(string command, CancellationToken token, int timeoutSeconds = 0, bool keepStdinOpen = false)
    {
        var timeout = timeoutSeconds > 0 ? timeoutSeconds : Math.Max(120, Settings.TimeoutSeconds);
        if (keepStdinOpen)
        {
            return RunInternalAsync(command, async ct =>
            {
                if (Transport is CliTransport cli)
                {
                    var args = BuildCommandArgs(command);
                    return await cli.RunArgumentsAsync(command, args, ct, timeout, true);
                }
                return await Transport.RunAsync(command, ct, timeout);
            }, token);
        }

        return RunInternalAsync(command, async ct => await Transport.RunAsync(command, ct, timeout), token);
    }

    private Task<Pm3CommandResult> RunSensitiveAsync(string command, string displayCommand, CancellationToken token, int timeoutSeconds)
    {
        var timeout = timeoutSeconds > 0 ? timeoutSeconds : Math.Max(120, Settings.TimeoutSeconds);
        return RunInternalAsync(command, async ct => await Transport.RunAsync(command, ct, timeout), token, displayCommand);
    }

    public Task<Pm3CommandResult> RunFlashAsync(IReadOnlyList<string> args, CancellationToken token)
    {
        if (Transport is not CliTransport cli)
        {
            return Task.FromResult(new Pm3CommandResult("flash", -1, false, [new LogLine("Flashing only supported by CLI transport.", Pm3OutputKind.Error, DateTime.Now)]));
        }

        return RunInternalAsync("flash " + string.Join(' ', args), ct => cli.RunArgumentsAsync("flash", args, ct, 900, false), token);
    }

    public async Task<CardInfo?> Read14aAsync(CancellationToken token)
    {
        var result = await RunAsync("hf 14a reader", token);
        Card = CardParser.Parse14aReader(result.RawText);
        return Card.Uid is null ? null : Card;
    }

    public async Task<CardInfo?> Read15Async(CancellationToken token)
    {
        var result = await RunAsync("hf 15 reader", token);
        var parsed = CardParser.Parse15Reader(result.RawText);
        Card = parsed.Uid is null ? Card : parsed;
        return Card;
    }

    public Task<Pm3CommandResult> DictScanAsync(
        string size,
        string dictionaryFile,
        string? customKey,
        bool targetA,
        bool targetB,
        int? targetBlock,
        bool fillEmulator,
        bool skipDefaultKeys,
        CancellationToken token)
    {
        var cmd = new List<string> { "hf mf chk", SizeFlag(size) };
        if (targetA && targetB) cmd.Add("-*");
        else if (targetA) cmd.Add("-a");
        else if (targetB) cmd.Add("-b");
        if (targetBlock is not null) cmd.Add($"--tblk {targetBlock}");
        if (fillEmulator) cmd.Add("--emu");
        if (skipDefaultKeys) cmd.Add("--no-default");
        if (!string.IsNullOrWhiteSpace(dictionaryFile)) cmd.Add($"-f {Path.GetFileName(dictionaryFile)}");
        if (!string.IsNullOrWhiteSpace(customKey)) cmd.Add($"-k {HexUtil.Normalize(customKey, 6)}");
        return RunAsync(string.Join(' ', cmd), token);
    }

    /// <summary>
    /// 快速字典校验（hf mf fchk）：设备端批量认证，速度比 hf mf chk 快一个量级，
    /// 输出与 chk 相同的标准密钥表。暴力破解循环按批调用它。
    /// </summary>
    public Task<Pm3CommandResult> FastDictScanAsync(string size, string dictionaryFile, bool skipDefaultKeys, CancellationToken token, int timeoutSeconds = 0)
    {
        var cmd = new List<string> { "hf mf fchk", SizeFlag(size) };
        if (skipDefaultKeys) cmd.Add("--no-default");
        if (!string.IsNullOrWhiteSpace(dictionaryFile)) cmd.Add($"-f {Path.GetFileName(dictionaryFile)}");
        return RunAsync(string.Join(' ', cmd), token, timeoutSeconds);
    }

    /// <summary>
    /// 只让设备查客户端内置默认密钥（63 个）加上传进来的候选密钥，不加载字典文件。
    /// 真机 1K 卡实测 2-4 秒；`hf mf autopwn -f mfc_default_keys.dic`（2511 键 × 2 策略）
    /// 每个密钥都单独刷一行，光输出就要几分钟。
    /// </summary>
    public Task<Pm3CommandResult> QuickUnlockAsync(string size, IEnumerable<string> candidateKeys, int? targetBlock, CancellationToken token)
    {
        var cmd = new List<string> { "hf mf chk", SizeFlag(size), "-*" };
        if (targetBlock is not null) cmd.Add($"--tblk {targetBlock}");
        var index = 0;
        foreach (var key in candidateKeys.Select(k => HexUtil.Normalize(k)).Where(k => k.Length == 12).Distinct())
        {
            // 客户端 -k 的缓冲区是 100 * 6 字节，超了会写坏，这里截断。
            if (index++ >= 100) break;
            cmd.Add($"-k {key}");
        }
        return RunAsync(string.Join(' ', cmd), token);
    }

    public Task<Pm3CommandResult> AutoPwnAsync(string size, string? dictionaryFile, string? knownKey, int? sector, bool keyA, CancellationToken token)
    {
        var cmd = new List<string> { "hf mf autopwn", SizeFlag(size) };
        if (sector is not null)
        {
            cmd.Add($"-s {sector}");
            cmd.Add(keyA ? "-a" : "-b");
        }
        if (!string.IsNullOrWhiteSpace(knownKey)) cmd.Add($"-k {HexUtil.Normalize(knownKey, 6)}");
        if (!string.IsNullOrWhiteSpace(dictionaryFile)) cmd.Add($"-f {Path.GetFileName(dictionaryFile)}");
        return RunAsync(string.Join(' ', cmd), token);
    }

    /// <summary>
    /// 静态 nonce 卡（国内仿卡最常见）的密钥恢复：一个已知密钥就能推出全部扇区。
    /// 真机 1K 卡实测 4 秒出 16/16，并打印和 hf mf chk 一样的密钥表。
    /// </summary>
    public Task<Pm3CommandResult> StaticNestedAsync(string size, int inputBlock, bool inputKeyA, string inputKey, CancellationToken token)
    {
        var cmd = $"hf mf staticnested {SizeFlag(size)} --blk {inputBlock} {(inputKeyA ? "-a" : "-b")} -k {HexUtil.Normalize(inputKey, 6)}";
        return RunAsync(cmd, token);
    }

    public Task<Pm3CommandResult> NestedAsync(string size, int inputBlock, bool inputKeyA, string inputKey, int targetBlock, bool targetKeyA, CancellationToken token, int inputKeyType = -1)
    {
        // -c 是客户端支持的 “Key A + offset” 键类型：4/5 = 后门 A/B，普通 A/B 仍用 -a/-b。
        var input = inputKeyType >= 0 ? $"-c {inputKeyType}" : (inputKeyA ? "-a" : "-b");
        var cmd = $"hf mf nested {SizeFlag(size)} --blk {inputBlock} {input} -k {HexUtil.Normalize(inputKey, 6)} --tblk {targetBlock} {(targetKeyA ? "--ta" : "--tb")} --emu";
        return RunAsync(cmd, token);
    }

    /// <summary>
    /// 目标键类型用 `--tc` 指定：固件提示用 `hf mf nested --blk 0 -a -k &lt;扇区0密钥&gt; --tblk 0 --tc 4`
    /// 反推未知的后门密钥。
    /// </summary>
    public Task<Pm3CommandResult> NestedTargetKeyTypeAsync(string size, int inputBlock, bool inputKeyA, string inputKey, int targetBlock, int targetKeyType, CancellationToken token)
    {
        var cmd = $"hf mf nested {SizeFlag(size)} --blk {inputBlock} {(inputKeyA ? "-a" : "-b")} -k {HexUtil.Normalize(inputKey, 6)} --tblk {targetBlock} --tc {targetKeyType}";
        return RunAsync(cmd, token);
    }

    public Task<Pm3CommandResult> HardNestedAsync(string size, int inputBlock, bool inputKeyA, string inputKey, int targetBlock, bool targetKeyA, string? targetKnownKey, CancellationToken token)
    {
        var cmd = new List<string>
        {
            "hf mf hardnested",
            SizeFlag(size),
            $"--blk {inputBlock}",
            inputKeyA ? "-a" : "-b",
            $"-k {HexUtil.Normalize(inputKey, 6)}",
            $"--tblk {targetBlock}",
            targetKeyA ? "--ta" : "--tb"
        };
        if (!string.IsNullOrWhiteSpace(targetKnownKey)) cmd.Add($"--tk {HexUtil.Normalize(targetKnownKey, 6)}");
        // hardnested 对硬扇区常常要跑几分钟，默认 120s 超时会被掐死，放宽到 10 分钟。
        return RunAsync(string.Join(' ', cmd), token, 600);
    }

    /// <summary>
    /// `hf mf dump` 自己不读模拟器里的密钥：不给 -k 它会去找 `hf-mf-&lt;UID&gt;-key.bin`，找不到直接
    /// `Error - can't find`（这就是真机上“提示没有找到”的来源）。所以先把已知密钥写成 192 字节的
    /// key.bin（前 16 个 KeyA + 后 16 个 KeyB），再用 -k 显式指给客户端。
    /// </summary>
    public async Task<Pm3CommandResult> DumpMifareAsync(
        string size,
        string outputBasePath,
        IEnumerable<KeyValuePair<int, (string? KeyA, string? KeyB)>> keys,
        CancellationToken token)
    {
        var sectorCount = MfcUnlockPipeline.SectorCount(size);
        var keyPath = outputBasePath + "-key.bin";
        WriteMifareKeyFile(keyPath, keys, sectorCount);
        var cmd = $"hf mf dump {SizeFlag(size)} -f \"{outputBasePath}\" -k \"{keyPath}\" --sk";
        return await RunAsync(cmd, token, 90);
    }

    private static void WriteMifareKeyFile(string path, IEnumerable<KeyValuePair<int, (string? KeyA, string? KeyB)>> keys, int sectorCount)
    {
        var lookup = keys.ToDictionary(kv => kv.Key, kv => kv.Value);
        const int keySize = 6;
        var bytes = new byte[sectorCount * keySize * 2];
        for (var sector = 0; sector < sectorCount; sector++)
        {
            lookup.TryGetValue(sector, out var pair);
            var a = KeyBytes(pair.KeyA);
            var b = KeyBytes(pair.KeyB);
            Array.Copy(a, 0, bytes, sector * keySize, keySize);
            Array.Copy(b, 0, bytes, (sectorCount + sector) * keySize, keySize);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path, bytes);
    }

    private static byte[] KeyBytes(string? hex)
    {
        var normalized = HexUtil.Normalize(hex);
        // 未知密钥填全 F：客户端会拿它去认证，失败也只是读不出那个扇区，不会把文件当短文件处理。
        return HexUtil.ToBytes(normalized.Length == 12 ? normalized : "FFFFFFFFFFFF");
    }

    /// <summary>`hf mf info`：卡片指纹 / 魔法卡 / PRNG / nonce / 已试出的扇区密钥，真机 2-3 秒。</summary>
    public Task<Pm3CommandResult> InfoAsync(CancellationToken token) => RunAsync("hf mf info", token, 60);

    /// <summary>Gen1a 魔法卡的免密钥读块，成功即说明可整卡直读。</summary>
    public Task<Pm3CommandResult> MagicReadBlockAsync(int block, CancellationToken token)
        => RunAsync($"hf mf cgetblk --blk {block}", token, 30);

    /// <summary>Gen1a 魔法卡整卡直读（真机 1K 卡 0.5 秒）。</summary>
    public Task<Pm3CommandResult> CsaveAsync(string size, string outputBasePath, CancellationToken token)
        => RunAsync($"hf mf csave {SizeFlag(size)} -f \"{outputBasePath}\"", token, 90);

    /// <summary>gen1a UID 魔术卡后门改卡号（其他卡会报错，先确认卡型）。</summary>
    public Task<Pm3CommandResult> SetMifareUidAsync(string uid, CancellationToken token)
        => RunAsync($"hf mf csetuid -u {HexUtil.Normalize(uid)}", token, 30);

    /// <summary>
    /// FM11RF08S 静态加密 nonce 攻击，不需要已知密钥。全随机密钥的最坏情况客户端自己
    /// 预估约 36 分钟（64 万候选在线逐个验证），这里放宽到 70 分钟；跑完会打印标准密钥表
    /// 并保存 hf-mf-&lt;UID&gt;-key.bin，提前掐断已解出的密钥全部作废。
    /// </summary>
    public Task<Pm3CommandResult> SenAsync(CancellationToken token) => RunAsync("hf mf sen", token, 4200);

    /// <summary>用指定键类型读单个块：0=A、1=B、4/5=后门 A/B（`-c` 参数）。</summary>
    public Task<Pm3CommandResult> ReadBlockKeyTypeAsync(int block, int keyType, string key, CancellationToken token)
        => RunAsync($"hf mf rdbl --blk {block} -c {keyType} -k {HexUtil.Normalize(key, 6)}", token, 30);

    /// <summary>
    /// 后门卡整卡直读：一个进程里连续执行每块一条 `rdbl -c`（客户端会把 `;` 切成多条命令逐条跑，
    /// 单块认证失败不影响后面的块）。每块都走一次后门认证，4K 卡 256 块约 10 秒。
    /// </summary>
    public Task<Pm3CommandResult> ReadAllBlocksKeyTypeAsync(int totalBlocks, int keyType, string key, CancellationToken token)
    {
        var keyHex = HexUtil.Normalize(key, 6);
        var builder = new System.Text.StringBuilder();
        for (var block = 0; block < totalBlocks; block++)
        {
            if (block > 0) builder.Append("; ");
            builder.Append($"hf mf rdbl --blk {block} -c {keyType} -k {keyHex}");
        }
        return RunAsync(builder.ToString(), token, 180);
    }

    /// <summary>针对常见弱 KDF（卡号派生、全 0/全 F 变体）的智能爆破。</summary>
    public Task<Pm3CommandResult> BruteAsync(string size, CancellationToken token)
        => RunAsync($"hf mf brute {SizeFlag(size)} --emu", token, 240);

    /// <summary>
    /// 弱 PRNG 卡、一个密钥都不知道时的首密钥恢复。注意 v4.23346 的
    /// `hf mf darkside` 没有 --mini/--1k/--2k/--4k 参数（只有 --blk/-b/-c），
    /// 传 SizeFlag 会被客户端拒绝（invalid option），攻击目标固定块 0 KeyA 即可。
    /// </summary>
    public Task<Pm3CommandResult> DarksideAsync(string size, CancellationToken token)
        => RunAsync("hf mf darkside", token, 240);

    public Task<Pm3CommandResult> WriteMifareBlockAsync(int block, bool useKeyB, string key, string data, bool force, CancellationToken token)
    {
        var cmd = $"hf mf wrbl --blk {block} {(useKeyB ? "-b" : "-a")} -k {HexUtil.Normalize(key, 6)} -d {HexUtil.Normalize(data, 16)}{(force ? " --force" : "")}";
        return RunAsync(cmd, token);
    }

    public Task<Pm3CommandResult> ReadMifareBlockAsync(int block, bool useKeyB, string key, CancellationToken token)
    {
        var cmd = $"hf mf rdbl --blk {block} {(useKeyB ? "-b" : "-a")} -k {HexUtil.Normalize(key, 6)} -v";
        return RunAsync(cmd, token);
    }

    public Task<Pm3CommandResult> LoadEmulatorFromDumpAsync(string dumpPath, string size, bool ultralight, int? qty, CancellationToken token)
    {
        var cmd = new List<string> { ultralight ? "hf mfu eload" : "hf mf eload", "-f", Quote(dumpPath) };
        if (!ultralight) cmd.Add(SizeFlag(size));
        if (qty is not null) cmd.Add($"-q {qty}");
        return RunAsync(string.Join(' ', cmd), token);
    }

    public Task<Pm3CommandResult> SimulateMifareAsync(string uid, string size, string? atqa, string? sak, bool readerAttack, CancellationToken token)
    {
        var cmd = new List<string> { "hf mf sim", SizeFlag(size) };
        if (!string.IsNullOrWhiteSpace(uid)) cmd.Add($"-u {HexUtil.Normalize(uid)}");
        if (!string.IsNullOrWhiteSpace(atqa)) cmd.Add($"--atqa {HexUtil.Normalize(atqa, 2)}");
        if (!string.IsNullOrWhiteSpace(sak)) cmd.Add($"--sak {HexUtil.Normalize(sak, 1)}");
        if (readerAttack) cmd.Add("-x");
        cmd.Add("-i");
        return RunAsync(string.Join(' ', cmd), token, timeoutSeconds: 0, keepStdinOpen: true);
    }

    public Task<Pm3CommandResult> Dump15Async(string? uid, string outputBaseName, CancellationToken token)
    {
        var safe = HexUtil.SafeFileName(outputBaseName);
        var cmd = new List<string> { "hf 15 dump", "-f", Quote(safe) };
        if (!string.IsNullOrWhiteSpace(uid)) cmd.Add($"-u {HexUtil.Normalize(uid, 8)}");
        else cmd.Add("-*");
        return RunAsync(string.Join(' ', cmd), token);
    }

    public Task<Pm3CommandResult> Restore15Async(string? uid, string dumpPath, CancellationToken token)
    {
        var cmd = new List<string> { "hf 15 restore", "-f", Quote(dumpPath) };
        if (!string.IsNullOrWhiteSpace(uid)) cmd.Add($"-u {HexUtil.Normalize(uid, 8)}");
        else cmd.Add("-*");
        return RunAsync(string.Join(' ', cmd), token);
    }

    public Task<Pm3CommandResult> Write15BlockAsync(string? uid, int page, string data, CancellationToken token)
    {
        var cmd = new List<string> { "hf 15 wrbl", "-b", page.ToString(), "-d", HexUtil.Normalize(data, 4) };
        if (!string.IsNullOrWhiteSpace(uid)) cmd.Add($"-u {HexUtil.Normalize(uid, 8)}");
        else cmd.Add("-*");
        return RunAsync(string.Join(' ', cmd), token);
    }

    public Task<Pm3CommandResult> Write15DsfidAsync(string? uid, int dsfid, CancellationToken token)
    {
        var cmd = new List<string> { "hf 15 writedsfid", "--dsfid", dsfid.ToString() };
        if (!string.IsNullOrWhiteSpace(uid)) cmd.Add($"-u {HexUtil.Normalize(uid, 8)}");
        else cmd.Add("-*");
        return RunAsync(string.Join(' ', cmd), token);
    }

    public Task<Pm3CommandResult> Set15UidAsync(string uid, bool gen2, bool gen3, CancellationToken token)
    {
        var cmd = new List<string> { "hf 15 csetuid", "-u", HexUtil.Normalize(uid, 8) };
        if (gen3) cmd.Add("--v3");
        else if (gen2) cmd.Add("--v2");
        return RunAsync(string.Join(' ', cmd), token);
    }

    public Task<Pm3CommandResult> DumpUltralightAsync(string? uid, string outputBaseName, string? key, CancellationToken token)
    {
        var safe = HexUtil.SafeFileName(outputBaseName);
        var cmd = new List<string> { "hf mfu dump", "-f", Quote(safe) };
        if (!string.IsNullOrWhiteSpace(key)) cmd.Add($"-k {HexUtil.Normalize(key)}");
        return RunAsync(string.Join(' ', cmd), token);
    }

    public Task<Pm3CommandResult> MfuInfoAsync(string? key, CancellationToken token)
        => RunAsync("hf mfu info" + KeyArg("-k", key), token, 90);

    public Task<Pm3CommandResult> MfuReadBlockAsync(int block, string? key, CancellationToken token)
        => RunAsync($"hf mfu rdbl -b {block}" + KeyArg("-k", key), token, 60);

    public Task<Pm3CommandResult> MfuNdefReadAsync(string? key, CancellationToken token)
        => RunAsync("hf mfu ndefread" + KeyArg("-k", key), token, 90);

    public Task<Pm3CommandResult> MfuNdefWriteUriAsync(string uri, string? key, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(uri)) throw new ArgumentException("NDEF URI 不能为空。");
        return RunAsync($"hf mfu ndefwrite --uri {Quote(CleanNdefText(uri))}" + KeyArg("-k", key), token, 180);
    }

    public Task<Pm3CommandResult> MfuNdefWriteTextAsync(string text, string lang, string? key, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("NDEF 文本不能为空。");
        var language = string.IsNullOrWhiteSpace(lang) || !lang.All(c => char.IsLetter(c) || c == '-') ? "en" : lang;
        return RunAsync($"hf mfu ndefwrite --text {Quote(CleanNdefText(text))} --lang {language}" + KeyArg("-k", key), token, 180);
    }

    public Task<Pm3CommandResult> MfuNdefFormatAsync(bool erase, string? key, CancellationToken token)
        => RunAsync("hf mfu ndefformat" + (erase ? " --erase" : "") + KeyArg("-k", key), token, 180);

    public Task<Pm3CommandResult> FelicaInfoAsync(bool noIcOptimizations, CancellationToken token)
        => RunAsync("hf felica info" + (noIcOptimizations ? " --no-ic-optimizations" : ""), token, 120);

    public Task<Pm3CommandResult> FelicaDumpAsync(string? idm, string outputBaseName, int retries, CancellationToken token)
    {
        var safe = HexUtil.SafeFileName(outputBaseName);
        var cmd = $"hf felica dump -f {Quote(safe)}";
        if (!string.IsNullOrWhiteSpace(idm)) cmd += $" --idm {HexUtil.Normalize(idm, 8)}";
        if (retries > 0) cmd += $" --retry {retries}";
        return RunAsync(cmd, token, 600);
    }

    public Task<Pm3CommandResult> FelicaLiteDumpAsync(string? idm, string? key, CancellationToken token)
    {
        var cmd = "hf felica litedump";
        if (!string.IsNullOrWhiteSpace(idm)) cmd += $" --idm {HexUtil.Normalize(idm, 8)}";
        if (!string.IsNullOrWhiteSpace(key))
        {
            var normalized = HexUtil.Normalize(key, 16);
            cmd += $" --key {normalized}";
        }
        return RunAsync(cmd, token, 600);
    }

    public Task<Pm3CommandResult> FelicaReadBlockAsync(string? idm, string serviceNumber, string serviceCode, string blockNumber, string blockElement, CancellationToken token)
    {
        var cmd = "hf felica rdbl";
        if (!string.IsNullOrWhiteSpace(idm)) cmd += $" --idm {HexUtil.Normalize(idm, 8)}";
        cmd += $" --sn {HexUtil.Normalize(serviceNumber, 1)}";
        cmd += $" --scl {HexUtil.Normalize(serviceCode, 2)}";
        cmd += $" --bn {HexUtil.Normalize(blockNumber, 1)}";
        cmd += $" --ble {HexUtil.Normalize(blockElement, 2)}";
        return RunAsync(cmd, token, 60);
    }

    public Task<Pm3CommandResult> EmrtdInfoAsync(EmrtdAuthInput auth, CancellationToken token)
        => RunAsync("hf emrtd info " + EmrtdAuthArguments(auth), token, 240);

    public Task<Pm3CommandResult> EmrtdDumpAsync(EmrtdAuthInput auth, string outputDirectory, CancellationToken token)
    {
        Directory.CreateDirectory(outputDirectory);
        return RunAsync($"hf emrtd dump {EmrtdAuthArguments(auth)} --dir {Quote(outputDirectory)}", token, 900);
    }

    public Task<Pm3CommandResult> EmrtdOfflineInfoAsync(string directory, CancellationToken token)
    {
        if (!Directory.Exists(directory)) throw new ArgumentException("离线 dump 目录不存在。");
        return RunAsync($"hf emrtd info --dir {Quote(directory)}", token, 180);
    }

    public Task<Pm3CommandResult> SeosInfoAsync(string? aid, int? privacyKey, int? authKey, string? keyFile, CancellationToken token)
    {
        var cmd = SeosKeyPrefix(keyFile) + "hf seos info" + SeosAidArg(aid);
        if (privacyKey is not null) cmd += $" --privacy-key {privacyKey}";
        if (authKey is not null) cmd += $" --auth-key {authKey}";
        return RunAsync(cmd, token, 120);
    }

    public Task<Pm3CommandResult> SeosGdfAsync(string? aid, int? privacyKey, string? keyFile, CancellationToken token)
    {
        var cmd = SeosKeyPrefix(keyFile) + "hf seos gdf" + SeosAidArg(aid);
        if (privacyKey is not null) cmd += $" --privacy-key {privacyKey}";
        return RunAsync(cmd, token, 120);
    }

    public Task<Pm3CommandResult> SeosPacsAsync(string? aid, string? oid, int? privacyKey, int? authKey, string? keyFile, CancellationToken token)
    {
        var cmd = SeosKeyPrefix(keyFile) + "hf seos pacs" + SeosAidArg(aid);
        if (!string.IsNullOrWhiteSpace(oid)) cmd += $" --oid {HexUtil.Normalize(oid)}";
        if (privacyKey is not null) cmd += $" --privacy-key {privacyKey}";
        if (authKey is not null) cmd += $" --auth-key {authKey}";
        return RunAsync(cmd, token, 120);
    }

    public Task<Pm3CommandResult> FmcosInfoAsync(CancellationToken token)
        => RunAsync("hf fmcos info", token, 60);

    public Task<Pm3CommandResult> FmcosBalanceAsync(string type, string? keyId, string? key, CancellationToken token)
    {
        var balanceType = type.Equals("passbook", StringComparison.OrdinalIgnoreCase) ? "passbook" : "wallet";
        var read = $"hf fmcos balance --type {balanceType}";
        return RunSensitiveAsync(FmcosAuthPrefix(keyId, key) + read, FmcosAuthDisplayPrefix(keyId, key) + read, token, 60);
    }

    public Task<Pm3CommandResult> FmcosHistoryAsync(string fid, int count, string? keyId, string? key, CancellationToken token)
    {
        var fileId = HexUtil.Normalize(fid, 1);
        var records = Math.Clamp(count, 0, 255);
        var read = $"hf fmcos history --fid {fileId} --count {records}";
        return RunSensitiveAsync(FmcosAuthPrefix(keyId, key) + read, FmcosAuthDisplayPrefix(keyId, key) + read, token, 120);
    }

    public Task<Pm3CommandResult> SearchLfAsync(CancellationToken token)
    {
        return RunAsync("lf search", token);
    }

    public Task<Pm3CommandResult> T55DetectAsync(string? password, bool allDownlink, CancellationToken token)
    {
        var cmd = "lf t55xx detect" + (string.IsNullOrWhiteSpace(password) ? "" : $" -p {HexUtil.Normalize(password, 4)}") + (allDownlink ? " --all" : "");
        return RunAsync(cmd, token);
    }

    public Task<Pm3CommandResult> ReadT55BlockAsync(int block, bool page1, string? password, CancellationToken token)
    {
        var cmd = $"lf t55xx read -b {block}{(page1 ? " --pg1" : "")}" + (string.IsNullOrWhiteSpace(password) ? "" : $" --pwd {HexUtil.Normalize(password, 4)} -o");
        return RunAsync(cmd, token);
    }

    public Task<Pm3CommandResult> WriteT55BlockAsync(int block, bool page1, string data, string? password, CancellationToken token)
    {
        var cmd = $"lf t55xx write -b {block}{(page1 ? " --pg1" : "")} -d {HexUtil.Normalize(data, 4)} --verify" +
                  (string.IsNullOrWhiteSpace(password) ? "" : $" --pwd {HexUtil.Normalize(password, 4)}");
        return RunAsync(cmd, token);
    }

    public Task<Pm3CommandResult> DumpT55Async(string outputBaseName, string? password, CancellationToken token)
    {
        var cmd = $"lf t55xx dump -f {Quote(HexUtil.SafeFileName(outputBaseName))}";
        if (!string.IsNullOrWhiteSpace(password)) cmd += $" -p {HexUtil.Normalize(password, 4)} --override";
        return RunAsync(cmd, token);
    }

    /// <summary>`lf t55xx dump --ns`：只读显示不落盘，输出里的块行解析后填右侧表格。</summary>
    public Task<Pm3CommandResult> DumpT55NoSaveAsync(string? password, CancellationToken token)
    {
        var cmd = "lf t55xx dump --ns";
        if (!string.IsNullOrWhiteSpace(password)) cmd += $" -p {HexUtil.Normalize(password, 4)} --override";
        return RunAsync(cmd, token);
    }

    /// <summary>把 dump 文件（bin/eml/json，48 字节）整卡写回 T55xx，带密码的卡在密码框里填好。</summary>
    public Task<Pm3CommandResult> RestoreT55Async(string filePath, string? password, CancellationToken token)
    {
        var cmd = $"lf t55xx restore -f {Quote(filePath)}";
        if (!string.IsNullOrWhiteSpace(password)) cmd += $" -p {HexUtil.Normalize(password, 4)}";
        return RunAsync(cmd, token);
    }

    /// <summary>读 T55xx 配置块并解释（调制方式、速率、是否带密码等）。</summary>
    public Task<Pm3CommandResult> T55InfoAsync(string? password, CancellationToken token)
    {
        var cmd = "lf t55xx info" + (string.IsNullOrWhiteSpace(password) ? "" : $" -p {HexUtil.Normalize(password, 4)}");
        return RunAsync(cmd, token);
    }

    /// <summary>字典扫密码：客户端自带 t55xx_default_pwds.dic（工作目录 = 客户端目录，裸文件名即可）。</summary>
    public Task<Pm3CommandResult> ChkT55PasswordsAsync(CancellationToken token)
        => RunAsync("lf t55xx chk -f t55xx_default_pwds.dic", token, 300);

    /// <summary>按范围爆破 T55xx 密码，范围大时非常慢，UI 要提示用户。</summary>
    public Task<Pm3CommandResult> BruteForceT55Async(string start, string end, CancellationToken token)
        => RunAsync($"lf t55xx bruteforce -s {HexUtil.Normalize(start, 4)} -e {HexUtil.Normalize(end, 4)}", token, 900);

    /// <summary>修复被克隆器写乱的密码（逐位翻转尝试），可选给一个基准密码。</summary>
    public Task<Pm3CommandResult> RecoverPwT55Async(string? password, CancellationToken token)
    {
        var cmd = "lf t55xx recoverpw";
        if (!string.IsNullOrWhiteSpace(password)) cmd += $" -p {HexUtil.Normalize(password, 4)}";
        return RunAsync(cmd, token, 900);
    }

    /// <summary>给 T55xx 设置/更换密码（写块 7 + 置配置块密码位）。旧密码只在卡已经带密码时填。</summary>
    public Task<Pm3CommandResult> ProtectT55Async(string? oldPassword, string newPassword, CancellationToken token)
    {
        var cmd = $"lf t55xx protect -n {HexUtil.Normalize(newPassword, 4)}";
        if (!string.IsNullOrWhiteSpace(oldPassword)) cmd = $"lf t55xx protect -p {HexUtil.Normalize(oldPassword, 4)} -n {HexUtil.Normalize(newPassword, 4)}";
        return RunAsync(cmd, token);
    }

    /// <summary>嗅探写卡器对 T55xx 发的命令（内部先跑 lf sniff 采样再解码），可抓到写卡器用的密码。</summary>
    public Task<Pm3CommandResult> SniffT55Async(CancellationToken token)
        => RunAsync("lf t55xx sniff", token, 300);

    public Task<Pm3CommandResult> CloneEm4100Async(string id, int clock, string target, CancellationToken token)
    {
        var cmd = new List<string> { "lf em 410x clone", "--id", HexUtil.Normalize(id, 5), "--clk", clock.ToString() };
        if (target.Equals("Q5", StringComparison.OrdinalIgnoreCase)) cmd.Add("--q5");
        if (target.Equals("EM", StringComparison.OrdinalIgnoreCase)) cmd.Add("--em");
        if (target.Equals("HitagS", StringComparison.OrdinalIgnoreCase)) cmd.Add("--hts");
        if (target.Equals("HitagU", StringComparison.OrdinalIgnoreCase)) cmd.Add("--htu");
        return RunAsync(string.Join(' ', cmd), token);
    }

    public Task<Pm3CommandResult> WipeT55Async(string? password, CancellationToken token)
    {
        var cmd = "lf t55xx wipe";
        if (!string.IsNullOrWhiteSpace(password)) cmd += $" -p {HexUtil.Normalize(password, 4)}";
        return RunAsync(cmd, token);
    }

    public IReadOnlyList<string> ListRecentOutputFiles(int minutes = 10)
    {
        if (!Directory.Exists(ClientDirectory())) return [];
        var anchor = _lastCommandStartedAt == DateTime.MinValue ? DateTime.Now : _lastCommandStartedAt;
        var since = anchor.AddMinutes(-Math.Max(0, minutes));
        try
        {
            return Directory.GetFiles(ClientDirectory(), "hf-*", SearchOption.AllDirectories)
                .Where(f => File.GetLastWriteTime(f) >= since)
                .OrderByDescending(File.GetLastWriteTime)
                .Take(80)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    /// <summary>不限时间，按 UID 在输出目录里找这张卡的历史文件。</summary>
    public IReadOnlyList<string> FindCardFiles(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid)) return [];
        var roots = new[] { OutputDirectory(), ClientDirectory() }
            .Distinct(StringComparer.OrdinalIgnoreCase);
        try
        {
            return roots
                .SelectMany(dir => Directory.EnumerateFiles(dir, $"*{uid}*", SearchOption.AllDirectories))
                .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".bin" or ".eml" or ".json" or ".asc" or ".dump")
                .OrderByDescending(File.GetLastWriteTime)
                .Take(40)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    public string ClientDirectory()
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(Settings.ClientPath));
        return dir ?? AppContext.BaseDirectory;
    }

    public string OutputDirectory()
    {
        var dir = string.IsNullOrWhiteSpace(Settings.OutputFolder) ? ClientDirectory() : Settings.OutputFolder;
        Directory.CreateDirectory(dir);
        return dir;
    }

    public void SaveSettings()
    {
        DictionaryService.SaveSettings(Settings);
    }

    public async Task<Pm3CommandResult> RunMacroLinesAsync(IEnumerable<string> lines, int delayMs, int loopCount, CancellationToken token)
    {
        List<LogLine> all = [];
        var command = "macro";
        for (var loop = 0; loop < Math.Max(1, loopCount); loop++)
        {
            foreach (var line in lines.Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#")))
            {
                if (token.IsCancellationRequested)
                {
                    all.Add(new LogLine("Macro stopped.", Pm3OutputKind.Warning, DateTime.Now));
                    return new Pm3CommandResult(command, -2, false, all);
                }

                all.Add(new LogLine($"loop {loop + 1}: {line}", Pm3OutputKind.Command, DateTime.Now));
                var result = await RunAsync(line, token);
                all.AddRange(result.Lines);
                if (delayMs > 0)
                {
                    await Task.Delay(delayMs, token);
                }
            }
        }
        return new Pm3CommandResult(command, 0, true, all);
    }

    public void Dispose()
    {
        Transport.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private async Task<Pm3CommandResult> RunInternalAsync(string command, Func<CancellationToken, Task<Pm3CommandResult>> action, CancellationToken token, string? displayCommand = null)
    {
        _lastCommandStartedAt = DateTime.Now;
        SetBusy(true);
        Emit(new LogLine($"UI >> {displayCommand ?? command}", Pm3OutputKind.Command, DateTime.Now));
        try
        {
            return await action(token);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void StartBuffering()
    {
        lock (_logBuffer)
        {
            _logBuffer.Clear();
        }
        _buffering = true;
    }

    private void FlushBuffering(bool concise, LogLine? conciseLine)
    {
        _buffering = false;
        List<LogLine> snapshot;
        lock (_logBuffer)
        {
            snapshot = [.. _logBuffer];
            _logBuffer.Clear();
        }

        if (concise)
        {
            if (conciseLine is not null)
            {
                RaiseLog(conciseLine);
            }
            return;
        }

        foreach (var line in snapshot)
        {
            RaiseLog(line);
        }
    }

    private void Emit(LogLine line)
    {
        if (_buffering)
        {
            lock (_logBuffer)
            {
                _logBuffer.Add(line);
            }
            return;
        }

        RaiseLog(line);
    }

    private void HookTransport() => Transport.LogReceived += OnTransportLog;

    private void UnhookTransport() => Transport.LogReceived -= OnTransportLog;

    private void OnTransportLog(object? sender, LogLine line) => Emit(line);

    private void RaiseLog(LogLine line) => LogReceived?.Invoke(this, line);

    private IReadOnlyList<string> BuildCommandArgs(string command)
    {
        var args = new List<string>();
        if (Settings.Incognito) args.Add("--incognito");
        if (!string.IsNullOrWhiteSpace(Settings.Port))
        {
            args.Add("-p");
            args.Add(Settings.Port.Trim());
        }
        // 蓝牙 SPP 链路在上一个进程退出后需要约 1s 才能再次打开，
        // 不带 -w 会立刻报 "invalid serial port"，-w 让客户端每 500ms 重试、最多等 20s
        if (BluetoothPortDetector.IsBluetoothPort(Settings.Port)) args.Add("-w");
        if (Settings.FlushStdout) args.Add("-f");
        args.Add("-c");
        args.Add(command.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Trim());
        return args;
    }

    private void SetBusy(bool value)
    {
        if (Busy == value) return;
        Busy = value;
        RaiseState();
    }

    private void RaiseState() => StateChanged?.Invoke(this, EventArgs.Empty);

    private static string KeyArg(string flag, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "";
        var normalized = HexUtil.Normalize(key);
        if (normalized.Length is not (8 or 32))
        {
            throw new ArgumentException("Ultralight / NTAG 密钥需要 4 字节（8 位十六进制）或 16 字节（32 位十六进制）。");
        }
        return $" {flag} {normalized}";
    }

    private static string CleanNdefText(string value)
    {
        var cleaned = value.Replace("\r", " ", StringComparison.Ordinal)
                           .Replace("\n", " ", StringComparison.Ordinal)
                           .Trim();
        if (cleaned.Any(c => c is ';' or '"' or '\''))
        {
            throw new ArgumentException("NDEF 内容不能含英文分号或单双引号：客户端 -c 用分号分隔命令，引号会被参数解析器吞掉。");
        }
        return cleaned;
    }

    private static string EmrtdAuthArguments(EmrtdAuthInput auth)
    {
        var args = new List<string>();
        var mrz = new string(auth.MrzLine2.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        if (mrz.Length > 0)
        {
            if (mrz.Length != 44 || !mrz.All(c => char.IsAsciiLetterOrDigit(c) || c == '<'))
            {
                throw new ArgumentException("MRZ 第二行必须是 44 个字母 / 数字 / < 字符，护照首页最下面两行中的第二行。");
            }
            args.Add($"-m {mrz}");
        }
        else
        {
            var document = new string(auth.DocumentNumber.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
            if (document.Length > 0)
            {
                if (document.Length > 9 || !document.All(c => char.IsAsciiLetterOrDigit(c) || c == '<'))
                {
                    throw new ArgumentException("证件号码最多 9 位字母或数字。");
                }
                args.Add($"-n {document}");
            }

            AddEmrtdDate(args, "-d", auth.DateOfBirth, "出生日期");
            AddEmrtdDate(args, "-e", auth.Expiry, "有效期");
        }

        var can = new string(auth.Can.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (can.Length > 0)
        {
            if (mrz.Length > 0 || !string.IsNullOrWhiteSpace(auth.DocumentNumber))
            {
                throw new ArgumentException("CAN 和 MRZ / 证件号认证只能二选一；使用 CAN（PACE）时请清空证件号、生日、有效期。");
            }
            if (can.Length > 14 || !can.All(char.IsAsciiDigit))
            {
                throw new ArgumentException("CAN 只能是 1–14 位数字，通常是 6 位。");
            }
            args.Add($"--can {can}");
        }

        if (auth.ForcePace && auth.ForceBac)
        {
            throw new ArgumentException("--pace 和 --bac 只能选一个。");
        }
        if (auth.ForceBac && mrz.Length == 0)
        {
            throw new ArgumentException("强制 BAC 需要 44 位 MRZ 第二行。");
        }
        if (auth.ForcePace && mrz.Length == 0 && can.Length == 0)
        {
            throw new ArgumentException("强制 PACE 需要 CAN 或 MRZ。");
        }
        if (auth.ForcePace) args.Add("--pace");
        if (auth.ForceBac) args.Add("--bac");
        return string.Join(' ', args);
    }

    private static void AddEmrtdDate(List<string> args, string flag, string value, string label)
    {
        var digits = new string(value.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (digits.Length == 0) return;
        if (digits.Length != 6 || !digits.All(char.IsAsciiDigit))
        {
            throw new ArgumentException($"{label}需要 6 位数字，格式 YYMMDD。");
        }
        args.Add($"{flag} {digits}");
    }

    private static string SeosKeyPrefix(string? keyFile)
    {
        if (string.IsNullOrWhiteSpace(keyFile)) return "";
        if (!File.Exists(keyFile)) throw new ArgumentException("SEOS 密钥文件不存在，先在密钥管理里生成 / 选择 .bin 文件。");
        return $"hf seos managekeys --load -f {Quote(keyFile)}; ";
    }

    private static string SeosAidArg(string? aid)
    {
        if (string.IsNullOrWhiteSpace(aid)) return "";
        var normalized = HexUtil.Normalize(aid);
        if (normalized.Length is 0 or > 32)
        {
            throw new ArgumentException("SEOS AID 需要 1–16 字节十六进制。");
        }
        return $" --aid {normalized}";
    }

    private static string FmcosAuthPrefix(string? keyId, string? key)
    {
        var hasId = !string.IsNullOrWhiteSpace(keyId);
        var hasKey = !string.IsNullOrWhiteSpace(key);
        if (!hasId && !hasKey) return "";
        if (!hasId || !hasKey) throw new ArgumentException("外部认证需要同时填写密钥 ID 和密钥。");

        var id = HexUtil.Normalize(keyId, 1);
        var normalized = HexUtil.Normalize(key);
        if (normalized.Length is not (16 or 32))
        {
            throw new ArgumentException("FMCOS 密钥需要 8 字节 DES（16 位十六进制）或 16 字节 3DES（32 位十六进制）。");
        }
        // -k 让设备保持射频场，后面的 balance / history 才能复用这次认证。
        return $"hf fmcos authexternal --id {id} --key {normalized} -k; ";
    }

    private static string FmcosAuthDisplayPrefix(string? keyId, string? key)
    {
        if (string.IsNullOrWhiteSpace(keyId) || string.IsNullOrWhiteSpace(key)) return "";
        return $"hf fmcos authexternal --id {HexUtil.Normalize(keyId, 1)} --key **** -k; ";
    }

    private static string FirstPort() => ListPorts().FirstOrDefault() ?? "COM3";

    private static string SizeFlag(string size) => size.Trim().ToLowerInvariant() switch
    {
        "mini" => "--mini",
        "2k" => "--2k",
        "4k" => "--4k",
        _ => "--1k"
    };

    private static string Quote(string value) => $"\"{value.Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
}

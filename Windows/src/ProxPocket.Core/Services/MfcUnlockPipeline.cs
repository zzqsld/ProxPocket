using ProxPocket.Core.Models;
using ProxPocket.Core.Transport;

namespace ProxPocket.Core.Services;

public enum UnlockStepStatus
{
    Pending,
    Running,
    Ok,
    Skipped,
    Failed
}

public sealed record UnlockStepUpdate(int Index, string Name, UnlockStepStatus Status, string Detail, double Seconds = 0);

public sealed class UnlockOptions
{
    public string Size { get; init; } = "1K";
    public IReadOnlyList<string> CandidateKeys { get; init; } = [];
    public string OutputDirectory { get; init; } = "";
    public bool AllowSlowAttacks { get; init; } = true;
    public bool AllowDarkside { get; init; } = true;
    public bool AllowDictionary { get; init; }
    public string? DictionaryFile { get; init; }

    /// <summary>知一求全：用户提供的一把已知密钥（12 位十六进制）。</summary>
    public string? SeedKey { get; init; }
    /// <summary>已知密钥所在的块号（默认 0，任意数据块/trailer 都算同一扇区）。</summary>
    public int SeedBlock { get; init; }
    /// <summary>已知密钥是 Key B（默认 Key A）。</summary>
    public bool SeedKeyB { get; init; }
}

public sealed class MfcUnlockResult
{
    public MfcCardInfo? Info { get; set; }
    public string Size { get; init; } = "1K";
    public int TotalSectors { get; init; }
    public Dictionary<int, (string? KeyA, string? KeyB)> Keys { get; } = [];
    public int SolvedSectors { get; set; }
    public string? DumpPath { get; set; }
    public bool Cancelled { get; set; }
    public List<UnlockStepUpdate> Steps { get; init; } = [];

    public bool Complete => TotalSectors > 0 && SolvedSectors >= TotalSectors;
}

/// <summary>
/// 自动解密流水线。先 hf mf info 给卡片分类（魔法卡/后门/半加密/全加密/PRNG/nonce 类型），
/// 再按代价从低到高逐级尝试，每步都记录结果和用时，密钥凑齐就停止后续破解步骤。
/// 卡型覆盖：
///   Gen1a 魔法卡（无论加不加密）→ csave 免密钥整卡直读；
///   支持后门的卡（含全加密）→ rdbl -c 4 后门认证逐块直读，密钥从 trailer 里取；
///   后门未知 → nested --tc 4 反推后门密钥（需要普通 nonce 和一个扇区 0 已知密钥）；
///   半加密/全加密无漏洞卡 → chk → staticnested / nested（失败扇区补 hardnested）→ sen → brute → darkside 逐级升级。
/// </summary>
public sealed class MfcUnlockPipeline
{
    public static readonly string[] StepNames =
    [
        "识别卡片",
        "魔法卡免密钥直读",
        "默认密钥 + 密钥库",
        "后门密钥直读",
        "静态 nonce 恢复",
        "逐扇区 nested",
        "FM11RF08S SEn",
        "弱密钥生成器爆破",
        "Darkside",
        "整本字典",
        "生成 dump"
    ];

    private readonly Pm3Service _service;

    public MfcUnlockPipeline(Pm3Service service) => _service = service;

    public static int SectorCount(string size) => size.ToUpperInvariant() switch
    {
        "MINI" => 5,
        "2K" => 32,
        "4K" => 40,
        _ => 16
    };

    public static int BlockCount(string size) => size.ToUpperInvariant() switch
    {
        "MINI" => 20,
        "2K" => 128,
        "4K" => 256,
        _ => 64
    };

    /// <summary>扇区号 → 该扇区 trailer 块号（4K 的后 8 个扇区每扇 16 块）。</summary>
    public static int TrailerBlock(int sector) => sector < 32 ? (sector * 4) + 3 : 128 + ((sector - 32) * 16) + 15;

    /// <summary>块号 → 所属扇区号（TrailerBlock 的逆映射，数据块/trailer 都算同一扇区）。</summary>
    public static int SectorOf(int block) => block < 128 ? Math.Clamp(block, 0, 127) / 4 : 32 + (Math.Clamp(block, 128, 255) - 128) / 16;

    private static int FirstBlock(int sector) => sector < 32 ? sector * 4 : 128 + ((sector - 32) * 16);

    /// <summary>
    /// 把结果拼成 `hf mf chk` 的密钥表行（未知位保持 `------------`），
    /// 让「本地密钥库」复用同一套 <see cref="MifareKeyTableParser"/> 解析。
    /// </summary>
    public static string FormatKeyTable(IReadOnlyDictionary<int, (string? KeyA, string? KeyB)> keys)
    {
        var lines = new List<string>();
        foreach (var sector in keys.Keys.OrderBy(s => s))
        {
            var (keyA, keyB) = keys[sector];
            var a = keyA?.Length == 12 ? keyA : "------------";
            var b = keyB?.Length == 12 ? keyB : "------------";
            lines.Add($"[+] {sector:D3} | {TrailerBlock(sector):D3} | {a} | {(keyA?.Length == 12 ? 1 : 0)} | {b} | {(keyB?.Length == 12 ? 1 : 0)}");
        }
        return string.Join('\n', lines);
    }

    public async Task<MfcUnlockResult> RunAsync(UnlockOptions options, IProgress<UnlockStepUpdate>? progress, CancellationToken ct)
    {
        var result = new MfcUnlockResult
        {
            Size = options.Size,
            TotalSectors = SectorCount(options.Size),
            Steps = StepNames.Select((name, i) => new UnlockStepUpdate(i, name, UnlockStepStatus.Pending, "")).ToList()
        };

        void Report(int index, UnlockStepStatus status, string detail, double? seconds = null)
        {
            var current = result.Steps[index];
            var update = current with
            {
                Status = status,
                Detail = detail,
                Seconds = seconds ?? current.Seconds
            };
            result.Steps[index] = update;
            progress?.Report(update);
        }

        try
        {
            // 0. 识别卡片
            Report(0, UnlockStepStatus.Running, "hf mf info…");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var infoResult = await _service.InfoAsync(ct);
            var info = MfcInfoParser.Parse(infoResult.RawText);
            if (info.Uid is null)
            {
                // 真机偶发选卡失败（卡片没放稳），重试一次再分类，避免把整条流水线误判成“未知卡”。
                infoResult = await _service.InfoAsync(ct);
                info = MfcInfoParser.Parse(infoResult.RawText);
            }
            result.Info = info;
            MergeKeys(result, info.KnownKeys);
            if (options.SeedKey is { Length: 12 } seedHex)
            {
                // 知一求全：把用户给的已知密钥作为种子并入结果，
                // 后面的 staticnested / nested 级联会自动拿它当起点（darkside 自然被跳过）。
                var seedSector = SectorOf(options.SeedBlock);
                MergeKeys(result, new[]
                {
                    new FoundKey(seedSector, options.SeedKeyB ? null : seedHex, options.SeedKeyB ? seedHex : null, 1, 1)
                });
            }
            Report(0, UnlockStepStatus.Ok,
                $"{info.Fingerprint ?? "指纹未知"} · 魔法卡 {info.MagicText} · {info.PrngText}{(info.NonceText.Length > 0 ? " · " + info.NonceText : "")}"
                + (info.BackdoorKey is not null ? $" · 后门密钥 {info.BackdoorKey}" : info.BackdoorSameAsKnownKey ? " · 后门 = 扇区 0 密钥" : info.BackdoorUnknown ? " · 有后门但密钥未知" : ""),
                watch.Elapsed.TotalSeconds);

            // 1. 魔法卡免密钥直读（Gen1a/Gen3 用 cgetblk 探一下，成功就整卡直读）
            ct.ThrowIfCancellationRequested();
            Report(1, UnlockStepStatus.Running, "hf mf cgetblk --blk 0…");
            watch.Restart();
            var probe = await _service.MagicReadBlockAsync(0, ct);
            if (probe.LooksSuccessful)
            {
                var baseName = Path.Combine(options.OutputDirectory, $"hf-mf-{info.Uid ?? "magic"}-{DateTime.Now:yyyyMMddHHmmss}");
                var save = await _service.CsaveAsync(options.Size, baseName, ct);
                var produced = FindDumpFile(baseName);
                var dump = produced is not null ? DumpService.Load(produced, "MIFARE") : null;
                if (dump is null || dump.Blocks.Count < BlockCount(options.Size))
                {
                    // csave 常在中途某个块上因 RF 抖动报 "read block send command error" 而整批作废，
                    // 换文件名重试一次（真机实测第二次通常完整读出）。
                    baseName = Path.Combine(options.OutputDirectory, $"hf-mf-{info.Uid ?? "magic"}-{DateTime.Now:HHmmss}-retry");
                    save = await _service.CsaveAsync(options.Size, baseName, ct);
                    produced = FindDumpFile(baseName);
                    dump = produced is not null ? DumpService.Load(produced, "MIFARE") : null;
                }
                if (dump is not null)
                {
                    MergeKeys(result, dump.SectorKeys);
                    result.DumpPath = produced;
                    Report(1, UnlockStepStatus.Ok,
                        $"魔法卡直读成功：{Path.GetFileName(produced)}（{dump.Blocks.Count} 块，免密钥）", watch.Elapsed.TotalSeconds);
                }
                else
                {
                    Report(1, UnlockStepStatus.Failed, save.LooksSuccessful ? "csave 成功但没找到输出文件" : "csave 失败（含一次重试）", watch.Elapsed.TotalSeconds);
                }
            }
            else
            {
                Report(1, UnlockStepStatus.Skipped, "不是 Gen1a 魔法卡（cgetblk 被拒）", watch.Elapsed.TotalSeconds);
            }

            // 2. 默认密钥 + 密钥库
            ct.ThrowIfCancellationRequested();
            if (result.DumpPath is null && result.SolvedSectors < result.TotalSectors)
            {
                Report(2, UnlockStepStatus.Running, $"hf mf chk（默认 63 键 + 密钥库 {options.CandidateKeys.Count} 个候选）…");
                watch.Restart();
                var chk = await _service.QuickUnlockAsync(options.Size, options.CandidateKeys, null, ct);
                MergeKeys(result, MifareKeyTableParser.Parse(chk.RawText));
                Report(2, result.SolvedSectors > 0 ? UnlockStepStatus.Ok : UnlockStepStatus.Failed,
                    $"{result.SolvedSectors}/{result.TotalSectors} 个扇区", watch.Elapsed.TotalSeconds);
            }
            else
            {
                Report(2, UnlockStepStatus.Skipped, "密钥已齐，跳过");
            }

            // 3. 后门密钥直读：info 确认后门存在时，用键类型 A+4 认证逐块读整卡（全加密也能读）
            ct.ThrowIfCancellationRequested();
            if (result.DumpPath is null && result.SolvedSectors < result.TotalSectors
                && (info.BackdoorKey is not null || info.BackdoorSameAsKnownKey || info.BackdoorUnknown))
            {
                Report(3, UnlockStepStatus.Running, "准备后门凭据…");
                watch.Restart();
                var (status, detail) = await BackdoorReadAsync(options, info, result, text => Report(3, UnlockStepStatus.Running, text), ct);
                Report(3, status, detail, watch.Elapsed.TotalSeconds);
            }
            else
            {
                Report(3, UnlockStepStatus.Skipped, result.DumpPath is not null ? "整卡数据已拿到，跳过"
                    : result.SolvedSectors >= result.TotalSectors ? "密钥已齐，跳过"
                    : "hf mf info 没有发现后门");
            }

            // 4. 静态 nonce（仿卡最常见）
            ct.ThrowIfCancellationRequested();
            if (result.SolvedSectors < result.TotalSectors)
            {
                var seed = Seed(result, info);
                if (seed is null)
                {
                    Report(4, UnlockStepStatus.Skipped, "还没有任何已知密钥，静态 nonce 攻击需要种子密钥");
                }
                else if (seed.KeyType >= 2)
                {
                    Report(4, UnlockStepStatus.Skipped, "只有后门密钥时 staticnested 用不了（客户端没有 -c 参数）");
                }
                else
                {
                    Report(4, UnlockStepStatus.Running, $"hf mf staticnested --blk {seed.Block}…");
                    watch.Restart();
                    var stat = await _service.StaticNestedAsync(options.Size, seed.Block, seed.IsKeyA, seed.Key, ct);
                    var added = MergeKeys(result, MifareKeyTableParser.Parse(stat.RawText), seed.Key, seed.Sector);
                    // 静态 nonce 卡一条命令就能推全部；报 “Normal nonce” 说明这张卡不适用。
                    var normalNonce = stat.RawText.Contains("Normal nonce detected", StringComparison.OrdinalIgnoreCase);
                    Report(4, normalNonce || added == 0 ? UnlockStepStatus.Skipped : UnlockStepStatus.Ok,
                        normalNonce ? "不是静态 nonce 卡（客户端报 Normal nonce）" : $"新增 {added} 个扇区密钥",
                        watch.Elapsed.TotalSeconds);
                }
            }
            else
            {
                Report(4, UnlockStepStatus.Skipped, "密钥已齐，跳过");
            }

            // 5. 逐扇区 nested
            ct.ThrowIfCancellationRequested();
            if (result.SolvedSectors < result.TotalSectors)
            {
                var seed = Seed(result, info);
                if (seed is null)
                {
                    Report(5, UnlockStepStatus.Skipped, "没有种子密钥");
                }
                else if (info.Nonce is MfcNonceKind.Static or MfcNonceKind.SuperStatic)
                {
                    Report(5, UnlockStepStatus.Skipped, "静态 nonce 卡：nested 会被客户端拒绝，靠静态 nonce 恢复或后门");
                }
                else
                {
                    var pending = Unsolved(result);
                    Report(5, UnlockStepStatus.Running, $"还剩 {pending.Count} 个扇区…");
                    watch.Restart();
                    var recovered = 0;
                    foreach (var sector in pending)
                    {
                        if (ct.IsCancellationRequested) break;
                        var one = await _service.NestedAsync(options.Size, seed.Block, seed.IsKeyA, seed.Key, TrailerBlock(sector), true, ct, seed.KeyType);
                        recovered += MergeKeys(result, MifareKeyTableParser.Parse(one.RawText), seed.Key, seed.Sector);
                        if (RecoveredKey(one.RawText) is { } found)
                        {
                            recovered += MergeKeys(result, new[] { new FoundKey(sector, found, null, 1, 0) });
                        }
                    }

                    // nested 失败的扇区兜底 hardnested：有的扇区 nonce 时序/射频抗 nested，
                    // hardnested 专啃这种硬骨头（慢一些，但常常能拿下剩下的 1-2 个扇区）。
                    var stubborn = Unsolved(result);
                    if (stubborn.Count > 0 && !ct.IsCancellationRequested)
                    {
                        Report(5, UnlockStepStatus.Running, $"nested 剩 {stubborn.Count} 个硬骨头扇区，补 hardnested…");
                        foreach (var sector in stubborn)
                        {
                            if (ct.IsCancellationRequested) break;
                            var hard = await _service.HardNestedAsync(options.Size, seed.Block, seed.IsKeyA, seed.Key, TrailerBlock(sector), true, null, ct);
                            recovered += MergeKeys(result, MifareKeyTableParser.Parse(hard.RawText), seed.Key, seed.Sector);
                            if (RecoveredKey(hard.RawText) is { } hardFound)
                            {
                                recovered += MergeKeys(result, new[] { new FoundKey(sector, hardFound, null, 1, 0) });
                            }
                        }
                    }
                    Report(5, recovered > 0 ? UnlockStepStatus.Ok : UnlockStepStatus.Failed,
                        recovered > 0 ? $"新增 {recovered} 个扇区密钥" : "nested 没有解出新密钥", watch.Elapsed.TotalSeconds);
                }
            }
            else
            {
                Report(5, UnlockStepStatus.Skipped, "密钥已齐，跳过");
            }

            // 6. FM11RF08S 静态加密 nonce
            ct.ThrowIfCancellationRequested();
            if (result.SolvedSectors < result.TotalSectors && options.AllowSlowAttacks &&
                (info.Nonce == MfcNonceKind.StaticEncrypted || (info.Fingerprint?.Contains("RF08S", StringComparison.OrdinalIgnoreCase) ?? false)))
            {
                Report(6, UnlockStepStatus.Running, "hf mf sen（FM11RF08S 静态加密 nonce 攻击，最坏约 36 分钟，勿中断）…");
                watch.Restart();
                var sen = await _service.SenAsync(ct);
                var added = MergeKeys(result, MifareKeyTableParser.Parse(sen.RawText));
                if (result.SolvedSectors < result.TotalSectors && sen.LooksSuccessful)
                {
                    var chk = await _service.QuickUnlockAsync(options.Size, options.CandidateKeys, null, ct);
                    added += MergeKeys(result, MifareKeyTableParser.Parse(chk.RawText));
                }
                Report(6, added > 0 ? UnlockStepStatus.Ok : UnlockStepStatus.Failed,
                    added > 0 ? $"新增 {added} 个扇区密钥" : "sen 没有解出可识别的密钥", watch.Elapsed.TotalSeconds);
            }
            else
            {
                Report(6, UnlockStepStatus.Skipped,
                    result.SolvedSectors >= result.TotalSectors ? "密钥已齐，跳过"
                    : !options.AllowSlowAttacks ? "已关闭慢速攻击"
                    : "不是 FM11RF08S 静态加密 nonce 卡");
            }

            // 7. 弱密钥生成器爆破
            ct.ThrowIfCancellationRequested();
            if (result.SolvedSectors < result.TotalSectors && options.AllowSlowAttacks)
            {
                Report(7, UnlockStepStatus.Running, "hf mf brute（常见弱 KDF：卡号派生、全 0/全 F 变体）…");
                watch.Restart();
                var brute = await _service.BruteAsync(options.Size, ct);
                var added = MergeKeys(result, MifareKeyTableParser.Parse(brute.RawText));
                if (result.SolvedSectors < result.TotalSectors && brute.LooksSuccessful)
                {
                    var chk = await _service.QuickUnlockAsync(options.Size, options.CandidateKeys, null, ct);
                    added += MergeKeys(result, MifareKeyTableParser.Parse(chk.RawText));
                }
                Report(7, added > 0 ? UnlockStepStatus.Ok : UnlockStepStatus.Failed,
                    added > 0 ? $"新增 {added} 个扇区密钥" : "没有命中常见弱 KDF", watch.Elapsed.TotalSeconds);
            }
            else
            {
                Report(7, UnlockStepStatus.Skipped,
                    result.SolvedSectors >= result.TotalSectors ? "密钥已齐，跳过"
                    : !options.AllowSlowAttacks ? "已关闭慢速攻击"
                    : "");
            }

            // 8. Darkside：一个密钥都没有、PRNG 又弱时，先撬出扇区 0 的 Key A
            ct.ThrowIfCancellationRequested();
            if (result.SolvedSectors == 0 && options.AllowDarkside)
            {
                if (info.Nonce is MfcNonceKind.Static or MfcNonceKind.SuperStatic or MfcNonceKind.StaticEncrypted)
                {
                    Report(8, UnlockStepStatus.Skipped, "静态 nonce 卡：darkside 依赖 nonce 变化，不会出结果");
                }
                else
                {
                    Report(8, UnlockStepStatus.Running, "hf mf darkside…");
                    watch.Restart();
                    var dark = await _service.DarksideAsync(options.Size, ct);
                    var found = RecoveredKey(dark.RawText);
                    if (found is not null)
                    {
                        MergeKeys(result, new[] { new FoundKey(0, found, null, 1, 0) });
                        const int seedBlock = 0;
                        var pending = Unsolved(result);
                        foreach (var sector in pending)
                        {
                            if (ct.IsCancellationRequested) break;
                            var one = await _service.NestedAsync(options.Size, seedBlock, true, found, TrailerBlock(sector), true, ct);
                            MergeKeys(result, MifareKeyTableParser.Parse(one.RawText), found, 0);
                            // nested 只打印 `found valid key [ X ]`，没有密钥表行，必须单独并入。
                            if (RecoveredKey(one.RawText) is { } nestedKey)
                            {
                                MergeKeys(result, new[] { new FoundKey(sector, nestedKey, null, 1, 0) });
                            }
                        }
                    }
                    Report(8, found is not null ? UnlockStepStatus.Ok : UnlockStepStatus.Failed,
                        found is not null ? $"扇区 0 Key A = {found}" : "darkside 没解出密钥", watch.Elapsed.TotalSeconds);
                }
            }
            else
            {
                Report(8, UnlockStepStatus.Skipped,
                    result.SolvedSectors > 0 ? "已有已知密钥，不需要 darkside" : "已关闭 darkside");
            }

            // 9. 整本字典（可选，慢）
            ct.ThrowIfCancellationRequested();
            if (result.SolvedSectors < result.TotalSectors && options.AllowDictionary && !string.IsNullOrWhiteSpace(options.DictionaryFile))
            {
                Report(9, UnlockStepStatus.Running, $"hf mf chk -f {Path.GetFileName(options.DictionaryFile)}（整本字典，慢）…");
                watch.Restart();
                var dict = await _service.DictScanAsync(options.Size, options.DictionaryFile, null, true, true, null, false, false, ct);
                var added = MergeKeys(result, MifareKeyTableParser.Parse(dict.RawText));
                Report(9, added > 0 ? UnlockStepStatus.Ok : UnlockStepStatus.Failed,
                    added > 0 ? $"新增 {added} 个扇区密钥" : "字典里没有这张卡的密钥", watch.Elapsed.TotalSeconds);
            }
            else
            {
                Report(9, UnlockStepStatus.Skipped,
                    options.AllowDictionary ? "密钥已齐，跳过" : "未勾选「允许整本字典」");
            }

            // 10. 生成 dump（必须密钥齐全）
            ct.ThrowIfCancellationRequested();
            if (result.DumpPath is null && result.SolvedSectors >= result.TotalSectors)
            {
                Report(10, UnlockStepStatus.Running, "hf mf dump…");
                watch.Restart();
                var baseName = Path.Combine(options.OutputDirectory, $"hf-mf-{info.Uid ?? "unknown"}-{DateTime.Now:yyyyMMddHHmmss}");
                var dump = await _service.DumpMifareAsync(options.Size, baseName, result.Keys, ct);
                var produced = FindDumpFile(baseName);
                if (produced is not null)
                {
                    result.DumpPath = produced;
                    Report(10, UnlockStepStatus.Ok, Path.GetFileName(produced), watch.Elapsed.TotalSeconds);
                }
                else
                {
                    Report(10, UnlockStepStatus.Failed, dump.LooksSuccessful ? "dump 成功但没找到输出文件" : "dump 失败，看控制台", watch.Elapsed.TotalSeconds);
                }
            }
            else
            {
                Report(10, UnlockStepStatus.Skipped, result.DumpPath is not null
                    ? "魔法卡 / 后门直读已经拿到整卡数据"
                    : $"还差 {result.TotalSectors - result.SolvedSectors} 个扇区密钥，dump 需要全部密钥");
            }
        }
        catch (OperationCanceledException)
        {
            result.Cancelled = true;
            var running = result.Steps.FirstOrDefault(s => s.Status == UnlockStepStatus.Running);
            if (running is not null)
            {
                Report(running.Index, UnlockStepStatus.Failed, "已取消");
            }
        }

        result.SolvedSectors = CountSolved(result);
        return result;
    }

    /// <summary>
    /// 后门直读：确定可用的后门凭据（密钥 / same as key A/B / nested --tc 4 反推），
    /// 逐块读整卡并落盘成 dump。密钥直接从每个扇区 trailer 里取，全加密卡不需要知道任何扇区密钥。
    /// </summary>
    private async Task<(UnlockStepStatus Status, string Detail)> BackdoorReadAsync(
        UnlockOptions options,
        MfcCardInfo info,
        MfcUnlockResult result,
        Action<string> stage,
        CancellationToken ct)
    {
        var candidates = new List<(int KeyType, string Key)>();
        if (info.BackdoorKey is { Length: 12 } backdoorKey)
        {
            candidates.Add((4, backdoorKey));
            // 少数克隆只认 B 侧后门；块 0 多试一次很便宜。
            candidates.Add((5, backdoorKey));
        }
        if (info.BackdoorSameAsKnownKey && result.Keys.TryGetValue(0, out var sector0))
        {
            if (sector0.KeyA is { Length: 12 } keyA) candidates.Add((4, keyA));
            if (sector0.KeyB is { Length: 12 } keyB) candidates.Add((5, keyB));
        }

        if (candidates.Count == 0 && info.BackdoorUnknown)
        {
            // 固件提示：hf mf nested --blk 0 -a -k <扇区0密钥> --tblk 0 --tc 4 可以反推未知后门密钥。
            if (info.Nonce is MfcNonceKind.Static or MfcNonceKind.SuperStatic or MfcNonceKind.StaticEncrypted)
            {
                return (UnlockStepStatus.Skipped, "后门密钥未知，而且是静态 nonce 卡（nested 反推需要普通 nonce）");
            }

            var seed = Seed(result, info);
            if (seed is null || seed.KeyType >= 2)
            {
                return (UnlockStepStatus.Skipped, "后门密钥未知，也没有能登录扇区 0 的已知密钥来反推");
            }

            stage("后门密钥未知，用 nested --tblk 0 --tc 4 反推…");
            var recover = await _service.NestedTargetKeyTypeAsync(options.Size, seed.Block, seed.IsKeyA, seed.Key, 0, 4, ct);
            if (RecoveredKey(recover.RawText) is not { } recovered)
            {
                return (UnlockStepStatus.Failed, "nested --tc 4 没能反推出后门密钥");
            }
            candidates.Add((4, recovered));
            candidates.Add((5, recovered));
        }

        if (candidates.Count == 0)
        {
            return (UnlockStepStatus.Skipped, "固件只报了「后门存在但密钥未知」，没法直接读");
        }

        (int KeyType, string Key)? usable = null;
        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            var probe = await _service.ReadBlockKeyTypeAsync(0, candidate.KeyType, candidate.Key, ct);
            if (MfcBlockParser.Parse(probe.RawText).ContainsKey(0))
            {
                usable = candidate;
                break;
            }
        }

        if (usable is not { } credential)
        {
            return (UnlockStepStatus.Failed, "后门凭据在块 0 认证失败");
        }

        var totalBlocks = BlockCount(options.Size);
        stage($"后门认证通过（keytype 0x{0x60 + credential.KeyType:X2}），整卡读 {totalBlocks} 块…");
        var read = await _service.ReadAllBlocksKeyTypeAsync(totalBlocks, credential.KeyType, credential.Key, ct);
        var blocks = MfcBlockParser.Parse(read.RawText);
        if (blocks.Count < totalBlocks)
        {
            return (UnlockStepStatus.Failed, $"只读到 {blocks.Count}/{totalBlocks} 块（部分扇区拒绝后门），没有生成 dump");
        }

        Directory.CreateDirectory(options.OutputDirectory);
        var dump = new CardDumpData { Protocol = "MIFARE" };
        for (var block = 0; block < totalBlocks; block++)
        {
            dump.Blocks.Add(blocks[block]);
        }

        var block0 = dump.Blocks[0];
        dump.Uid = HexUtil.ToHex(block0[..4]);
        dump.Sak = HexUtil.ToHex(block0[5..6]);
        dump.Atqa = HexUtil.ToHex(block0[6..8]);
        for (var sector = 0; sector < result.TotalSectors; sector++)
        {
            var trailer = dump.Blocks[TrailerBlock(sector)];
            dump.SectorKeys[sector] = (
                UsefulKey(HexUtil.ToHex(trailer[..6])),
                UsefulKey(HexUtil.ToHex(trailer[10..16])),
                HexUtil.ToHex(trailer[6..10]));
        }

        var baseName = Path.Combine(options.OutputDirectory, $"hf-mf-{info.Uid ?? "unknown"}-{DateTime.Now:yyyyMMddHHmmss}");
        var jsonPath = baseName + ".json";
        DumpService.SaveMifareBin(baseName + ".bin", dump);
        DumpService.SaveMifareJson(jsonPath, dump);
        MergeKeys(result, dump.SectorKeys);
        result.DumpPath = jsonPath;
        return (UnlockStepStatus.Ok,
            $"后门直读成功：{totalBlocks} 块，{result.SolvedSectors}/{result.TotalSectors} 个扇区密钥来自 trailer");
    }

    private static string? FindDumpFile(string baseName)
    {
        foreach (var ext in new[] { ".json", ".bin" })
        {
            var path = baseName + ext;
            if (File.Exists(path)) return path;
        }
        return null;
    }

    /// <summary>后门 trailer 里如果被访问位屏蔽，读回来是全 0；这种值不当密钥用。</summary>
    private static string? UsefulKey(string? hex)
    {
        var normalized = HexUtil.Normalize(hex);
        return normalized.Length == 12 && normalized != "000000000000" ? normalized : null;
    }

    private sealed record SeedKey(int Sector, int Block, bool IsKeyA, string Key, int KeyType);

    private static SeedKey? Seed(MfcUnlockResult result, MfcCardInfo info)
    {
        var withA = result.Keys.Where(kv => kv.Value.KeyA?.Length == 12).OrderBy(kv => kv.Key).FirstOrDefault();
        if (withA.Value.KeyA is { Length: 12 } keyA)
        {
            return new SeedKey(withA.Key, FirstBlock(withA.Key), true, keyA, 0);
        }

        var withB = result.Keys.Where(kv => kv.Value.KeyB?.Length == 12).OrderBy(kv => kv.Key).FirstOrDefault();
        if (withB.Value.KeyB is { Length: 12 } keyB)
        {
            return new SeedKey(withB.Key, FirstBlock(withB.Key), false, keyB, 1);
        }

        // 只有后门密钥时，nested 用 -c 4 也能当输入凭据（但 staticnested 不支持）。
        return info.BackdoorKey is { Length: 12 } backdoor ? new SeedKey(0, 0, true, backdoor, 4) : null;
    }

    private static List<int> Unsolved(MfcUnlockResult result) =>
        Enumerable.Range(0, result.TotalSectors)
            .Where(s => !result.Keys.TryGetValue(s, out var kv) || (kv.KeyA?.Length != 12 && kv.KeyB?.Length != 12))
            .ToList();

    private static int CountSolved(MfcUnlockResult result) =>
        Enumerable.Range(0, result.TotalSectors)
            .Count(s => result.Keys.TryGetValue(s, out var kv) && (kv.KeyA?.Length == 12 || kv.KeyB?.Length == 12));

    private static int MergeKeys(MfcUnlockResult result, IEnumerable<FoundKey> rows, string? seedKey = null, int seedSector = -1)
    {
        var before = CountSolved(result);
        foreach (var row in rows)
        {
            if (row.Sector < 0 || row.Sector >= result.TotalSectors) continue;
            var current = result.Keys.TryGetValue(row.Sector, out var existing) ? existing : (null, null);
            var a = row.KeyA ?? (row.Sector == seedSector ? seedKey : null) ?? current.Item1;
            var b = row.KeyB ?? current.Item2;
            if (a is null && b is null) continue;
            result.Keys[row.Sector] = (a, b);
        }
        result.SolvedSectors = CountSolved(result);
        return result.SolvedSectors - before;
    }

    private static int MergeKeys(MfcUnlockResult result, Dictionary<int, (string? KeyA, string? KeyB)> rows)
    {
        return MergeKeys(result, rows.Select(kv => new FoundKey(kv.Key, kv.Value.KeyA, kv.Value.KeyB, 1, 1)));
    }

    private static int MergeKeys(MfcUnlockResult result, Dictionary<int, (string? KeyA, string? KeyB, string AccessBits)> rows)
    {
        return MergeKeys(result, rows.Select(kv => new FoundKey(kv.Key, kv.Value.KeyA, kv.Value.KeyB, 1, 1)));
    }

    /// <summary>从 nested/darkside 的单行结果里取密钥：`found valid key [ 6741B1365916 ]`。</summary>
    private static string? RecoveredKey(string output)
    {
        foreach (var raw in output.Split('\n'))
        {
            var line = Pm3OutputParser.StripAnsi(raw);
            var index = line.IndexOf("found valid key", StringComparison.OrdinalIgnoreCase);
            if (index < 0) index = line.IndexOf("Found Key:", StringComparison.OrdinalIgnoreCase);
            if (index < 0) continue;
            var open = line.IndexOf('[', index);
            var close = line.IndexOf(']', open + 1);
            if (open < 0 || close < 0) continue;
            var hex = line[(open + 1)..close].Trim();
            if (hex.Length == 12 && hex.All(Uri.IsHexDigit)) return hex.ToUpperInvariant();
        }
        return null;
    }
}
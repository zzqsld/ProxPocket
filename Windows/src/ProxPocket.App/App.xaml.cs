using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ProxPocket.App.ViewModels;
using ProxPocket.App.Views;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;
using ProxPocket.Core.Transport;

namespace ProxPocket.App;

public partial class App : Application
{
    /// <summary>--selftest / --screenshot 等无界面模式：ViewModel 里不弹任何 MessageBox。</summary>
    public static bool IsHeadless { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        var selfTest = e.Args.Contains("--selftest", StringComparer.OrdinalIgnoreCase);
        var probe = e.Args.Contains("--probe", StringComparer.OrdinalIgnoreCase);
        var screenshot = IndexOfFlag(e.Args, "--screenshot");
        IsHeadless = selfTest || screenshot >= 0;

        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        if (selfTest)
        {
            RunSelfTest();
            Shutdown();
            return;
        }

        if (screenshot >= 0)
        {
            RunScreenshotRender();
            Shutdown();
            return;
        }

        if (probe)
        {
            _ = RunProbeAsync();
            return;
        }

        new MainWindow().Show();
    }

    private async Task RunProbeAsync()
    {
        var log = new StringBuilder();
        using var service = new Pm3Service();
        try
        {
            var client = await service.ProbeClientAsync(CancellationToken.None);
            log.AppendLine($"客户端探测 success={client.LooksSuccessful} version={service.ClientVersion}");

            var connect = await service.ConnectAsync(CancellationToken.None);
            log.AppendLine($"连接 {service.Settings.Port} success={connect.LooksSuccessful}");
            log.AppendLine($"设备 {service.Device?.Summary ?? "无"}");
            log.AppendLine($"型号判定 PM3Max={service.Device?.IsPm3MaxFamily.ToString() ?? "-"} caps={service.Device?.CapabilitiesText ?? "-"}");
            foreach (var line in connect.Lines.Take(40))
            {
                log.AppendLine($"  [{line.Kind}] {line.Text}");
            }

            var read = await service.RunAsync("hf 14a reader", CancellationToken.None, 90);
            var card = CardParser.Parse14aReader(read.RawText);
            log.AppendLine($"读卡 success={read.LooksSuccessful} uid={card.Uid ?? "-"} type={card.TypeGuess ?? "-"}");
            if (card.Uid is not null)
            {
                var files = service.FindCardFiles(card.Uid);
                var picked = DumpService.PickDumpFile(files, card.Uid);
                log.AppendLine($"这张卡的历史文件 {files.Count} 个，选中：{picked ?? "无"}");
                if (picked is not null)
                {
                    var dump = DumpService.Load(picked, "MIFARE");
                    log.AppendLine($"载入 {Path.GetFileName(picked)}：{dump.Blocks.Count} 块 / {dump.SectorKeys.Count} 组密钥 / uid={dump.Uid ?? "-"}");
                    foreach (var kv in dump.SectorKeys.OrderBy(k => k.Key).Take(16))
                    {
                        log.AppendLine($"  扇区{kv.Key:D2} A={kv.Value.KeyA ?? "-"} AC={kv.Value.AccessBits ?? "-"} B={kv.Value.KeyB ?? "-"}");
                    }
                }

                var vault = DictionaryService.SectorKeysForUid(card.Uid);
                log.AppendLine($"本地密钥库里这张卡有 {vault.Count} 个扇区的密钥");

                var candidates = vault.SelectMany(kv => new[] { kv.Value.KeyA, kv.Value.KeyB })
                    .Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k!).Distinct().ToList();
                var options = new UnlockOptions
                {
                    Size = "1K",
                    CandidateKeys = candidates,
                    OutputDirectory = service.OutputDirectory(),
                    AllowSlowAttacks = false,
                    AllowDarkside = false
                };
                var pipeline = new MfcUnlockPipeline(service);
                var result = await pipeline.RunAsync(options, null, CancellationToken.None);
                log.AppendLine($"解密流水线：{result.SolvedSectors}/{result.TotalSectors} 个扇区，"
                               + $"dump={result.DumpPath ?? "无"}");
                foreach (var step in result.Steps)
                {
                    log.AppendLine($"  步骤{step.Index + 1} [{step.Status}] {step.Name} {step.Seconds:F1}s：{step.Detail}");
                }
            }
        }
        catch (Exception ex)
        {
            log.AppendLine($"FAIL {ex.Message}");
        }
        finally
        {
            var path = Path.Combine(Path.GetTempPath(), "proxpocket-probe.txt");
            File.WriteAllText(path, log.ToString());
            Dispatcher.InvokeShutdown();
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Report(e.Exception);
        e.Handled = true;
        Shutdown();
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            Report(ex);
        }
    }

    private static void Report(Exception ex)
    {
        MessageBox.Show(ex.Message + Environment.NewLine + ex.StackTrace, "ProxPocket 出现未处理的异常",
            MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private static (PageViewModelBase Vm, Func<UserControl> View)[] BuildPages(Pm3Service service)
    {
        var highFrequency = new HighFrequencyViewModel(service);
        var iso15 = new Iso15ViewModel(service);
        var felica = new FelicaViewModel(service);
        var emrtd = new EmrtdViewModel(service);
        var seos = new SeosViewModel(service);
        var fmcos = new FmcosViewModel(service);
        var group = new HighFrequencyGroupViewModel(highFrequency, iso15, felica, emrtd, seos, fmcos);

        return
        [
            (new DeviceViewModel(service), () => new DeviceView()),
            (group, () => new HighFrequencyGroupView()),
            (highFrequency, () => new HighFrequencyView()),
            (iso15, () => new Iso15View()),
            (felica, () => new FelicaView()),
            (emrtd, () => new EmrtdView()),
            (seos, () => new SeosView()),
            (fmcos, () => new FmcosView()),
            (new LowFrequencyViewModel(service), () => new LowFrequencyView()),
            (new SniffViewModel(service), () => new SniffView()),
            (new DictionaryViewModel(service), () => new DictionaryView()),
            (new MacroViewModel(service), () => new MacroView()),
            (new FirmwareViewModel(service), () => new FirmwareView()),
            (new TerminalViewModel(service), () => new TerminalView())
        ];
    }

    private void RunScreenshotRender()
    {
        var dir = Path.Combine(Path.GetTempPath(), "proxpocket-ui");
        Directory.CreateDirectory(dir);
        var log = new StringBuilder();
        var service = new Pm3Service();
        service.SetTransport(new FakeTransport());
        var index = 1;
        foreach (var (vm, viewFactory) in BuildPages(service))
        {
            try
            {
                var content = viewFactory();
                content.DataContext = vm;
                // 和主窗口里的真实内容区一致：1360 宽减去 188 导航栏，555 高减去菜单/控制台/状态栏。
                content.Measure(new Size(1170, 555));
                content.Arrange(new Rect(0, 0, 1170, 555));
                content.UpdateLayout();
                foreach (var dpi in new[] { 96, 120, 144, 192 })
                {
                    var file = Path.Combine(dir, $"{index:D2}-{SafeName(vm.Title)}-{dpi}dpi.png");
                    SavePng(content, file, 1170, 555, dpi);
                    log.AppendLine($"OK   {file}");
                }
                LogGridGeometry(log, content);
            }
            catch (Exception ex)
            {
                log.AppendLine($"FAIL {vm.Title}: {ex.GetType().Name} {ex.Message}");
            }
            index++;
        }
        File.WriteAllText(Path.Combine(dir, "index.txt"), log.ToString());
        CheckButtonBorders(log, dir);
        File.WriteAllText(Path.Combine(dir, "index.txt"), log.ToString());
    }

    /// <summary>
    /// 按钮四条边是否真的画出来。1px 描边骑在边线正中间，150% 缩放下靠外那半个像素会被裁掉，
    /// 96 DPI 渲染看不到问题，所以按 96/144 两种 DPI 各渲一次，再逐条边数深色像素。
    /// </summary>
    private static void CheckButtonBorders(StringBuilder log, string dir)
    {
        var style = (Style)Current.Resources["CompactFeatureButton"];
        foreach (var dpi in new[] { 96.0, 144.0 })
        {
            var button = new Button { Content = "读卡类型", Style = style, Width = 100, Height = 30 };
            // 对照组：老写法（Border + 1px 描边），用来看这个检查是不是真能抓到丢边。
            var stroked = new Border
            {
                Width = 100,
                Height = 30,
                Background = new SolidColorBrush(Color.FromRgb(0xED, 0xEB, 0xE3)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x3E, 0x3E, 0x38)),
                BorderThickness = new Thickness(1),
                SnapsToDevicePixels = true,
                Child = new TextBlock { Text = "读卡类型", HorizontalAlignment = HorizontalAlignment.Center }
            };
            var canvasA = Host(button);
            var canvasB = Host(stroked);

            MeasureEdges("按钮样式", canvasA, dpi, dir, log);
            MeasureEdges("描边对照", canvasB, dpi, dir, log);
        }

        static Canvas Host(FrameworkElement child)
        {
            var canvas = new Canvas { Width = 140, Height = 70, Background = Brushes.White };
            Canvas.SetLeft(child, 0.5);
            Canvas.SetTop(child, 0.5);
            canvas.Children.Add(child);
            canvas.Measure(new Size(140, 70));
            canvas.Arrange(new Rect(0, 0, 140, 70));
            canvas.UpdateLayout();
            return canvas;
        }

        static void MeasureEdges(string label, Canvas canvas, double dpi, string dir, StringBuilder log)
        {
            var px = (int)Math.Round(140 * dpi / 96);
            var py = (int)Math.Round(70 * dpi / 96);
            var bitmap = new RenderTargetBitmap(px, py, dpi, dpi, PixelFormats.Pbgra32);
            bitmap.Render(canvas);
            var pixels = new byte[px * py * 4];
            bitmap.CopyPixels(pixels, px * 4, 0);

            var left = px;
            var right = -1;
            var top = py;
            var bottom = -1;
            var dark = new bool[px * py];
            for (var y = 0; y < py; y++)
            {
                for (var x = 0; x < px; x++)
                {
                    var i = (y * px + x) * 4;
                    // #3E3E38 是启用态的边框色，白色背景和米色填充都远亮于这个阈值。
                    var isDark = pixels[i] < 140 && pixels[i + 1] < 140 && pixels[i + 2] < 140;
                    dark[y * px + x] = isDark;
                    if (!isDark) continue;
                    if (x < left) left = x;
                    if (x > right) right = x;
                    if (y < top) top = y;
                    if (y > bottom) bottom = y;
                }
            }

            if (right < left || bottom < top)
            {
                log.AppendLine($"FAIL {label} @{dpi:F0}dpi：一个深色像素都没找到");
                return;
            }

            var rows = new (string name, int count)[]
            {
                ("上", CountRow(top, left, right, px, dark)),
                ("下", CountRow(bottom, left, right, px, dark)),
                ("左", CountCol(left, top, bottom, px, dark)),
                ("右", CountCol(right, top, bottom, px, dark))
            };
            var spans = new[] { right - left + 1, right - left + 1, bottom - top + 1, bottom - top + 1 };
            var allOk = true;
            for (var i = 0; i < 4; i++)
            {
                if (rows[i].count >= spans[i] * 0.9) continue;
                allOk = false;
                log.AppendLine($"     @{dpi:F0}dpi {rows[i].name}边只有 {rows[i].count}/{spans[i]} 个像素");
            }
            log.AppendLine($"{(allOk ? "OK  " : "FAIL")} {label} 四边完整 @{dpi:F0}dpi（bbox {left},{top}-{right},{bottom}）");

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(dir, $"border-{(label == "按钮样式" ? "button" : "stroke")}-{dpi:F0}dpi.png"));
            encoder.Save(stream);
        }

        static int CountRow(int y, int x0, int x1, int px, bool[] dark)
        {
            var count = 0;
            for (var x = x0; x <= x1; x++)
            {
                if (dark[(y * px) + x]) count++;
            }
            return count;
        }

        static int CountCol(int x, int y0, int y1, int px, bool[] dark)
        {
            var count = 0;
            for (var y = y0; y <= y1; y++)
            {
                if (dark[(y * px) + x]) count++;
            }
            return count;
        }
    }

    private static void LogGridGeometry(StringBuilder log, DependencyObject root)
    {
        if (root is not DataGrid grid)
        {
            foreach (var child in LogicalChildren(root)) LogGridGeometry(log, child);
            return;
        }
        log.AppendLine($"     DataGrid 宽 {grid.ActualWidth:F0} 列合计 {grid.Columns.Sum(c => c.ActualWidth):F0}");
        foreach (System.Windows.Controls.DataGridColumn column in grid.Columns)
        {
            log.AppendLine($"       {column.Header} 宽 {column.ActualWidth:F0} ({column.Width})");
        }

        static IEnumerable<DependencyObject> LogicalChildren(DependencyObject node)
        {
            if (node is Visual)
            {
                var count = VisualTreeHelper.GetChildrenCount(node);
                for (var i = 0; i < count; i++) yield return VisualTreeHelper.GetChild(node, i);
            }
        }
    }

    private static void SavePng(FrameworkElement element, string file, int width, int height, int dpi)
    {
        var pixelWidth = (int)Math.Round(width * dpi / 96d);
        var pixelHeight = (int)Math.Round(height * dpi / 96d);
        var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    private static string SafeName(string name) =>
        string.Join("_", name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));

    private static int IndexOfFlag(string[] args, string flag)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }

    private void RunSelfTest()
    {
        var log = new StringBuilder();
        var service = new Pm3Service();
        service.SetTransport(new FakeTransport());

        var pairs = BuildPages(service);
        var highFrequency = pairs.Select(pair => pair.Vm).OfType<HighFrequencyViewModel>().Single();

        var path = Path.Combine(Path.GetTempPath(), "proxpocket-selftest.txt");
        try
        {
            RunRecentDumpChecks(log, service, highFrequency);

            foreach (var (vm, viewFactory) in pairs)
            {
                Window? window = null;
                try
                {
                    var content = viewFactory();
                    content.DataContext = vm;
                    window = new Window
                    {
                        Content = content,
                        Width = 1200,
                        Height = 800,
                        Left = -4000,
                        Top = 0,
                        ShowInTaskbar = false,
                        ShowActivated = false
                    };
                    window.Show();
                    window.UpdateLayout();
                    window.Close();
                    log.AppendLine($"OK   {vm.Title}");
                }
                catch (Exception ex)
                {
                    log.AppendLine($"FAIL {vm.Title}: {ex.GetType().Name} {ex.Message}");
                    try
                    {
                        window?.Close();
                    }
                    catch
                    {
                    }
                }
            }

            log.AppendLine("--- 脱敏诊断报告自检 ---");
            RunSupportReportChecks(log);
            log.AppendLine("--- 解析自检 ---");
            RunParserChecks(log);
            log.AppendLine("--- dump 往返自检 ---");
            RunDumpChecks(log);
            log.AppendLine("--- 解密流水线自检（模拟卡） ---");
            RunPipelineChecks(log);
        }

        finally
        {
            File.WriteAllText(path, log.ToString());
        }
    }

    private static void RunSupportReportChecks(StringBuilder log)
    {
        var settings = new Pm3Settings(
            @"C:\Users\alice\SECRET-SENTINEL\proxmark3.exe",
            "COM7",
            OutputFolder: @"C:\Users\alice\SECRET-SENTINEL");
        var device = new DeviceInfo(
            "v4.23346",
            "SECRET-SENTINEL",
            "UID-SENTINEL",
            null,
            "SECRET-SENTINEL",
            null,
            11,
            true,
            8192,
            new Dictionary<string, string> { ["UID"] = "UID-SENTINEL" });
        var report = SupportReportBuilder.Build(
            "1.0.0",
            ".NET 10",
            "Windows",
            "X64",
            settings,
            false,
            @"C:\Users\alice\SECRET-SENTINEL\v4.23346",
            new string('A', 64),
            true,
            device,
            true);

        Expect(log, "诊断报告保留受限版本与指纹",
            report.Contains("v4.23346", StringComparison.Ordinal)
            && report.Contains(new string('A', 64), StringComparison.Ordinal)
            && report.Contains("COM7", StringComparison.Ordinal),
            "版本、SHA-256、COM 口");
        Expect(log, "诊断报告省略路径和设备原始字段",
            !report.Contains(@"C:\Users\alice", StringComparison.OrdinalIgnoreCase)
            && !report.Contains("SECRET-SENTINEL", StringComparison.Ordinal)
            && !report.Contains("UID-SENTINEL", StringComparison.Ordinal),
            "未发现测试哨兵");
    }

    private static void RunRecentDumpChecks(StringBuilder log, Pm3Service service, HighFrequencyViewModel viewModel)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"proxpocket-history-{Guid.NewGuid():N}");
        var historyFile = Path.Combine(directory, "hf-mf-history-dump.json");
        var originalSettings = service.Settings;
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(historyFile, "{}");
            service.Settings = originalSettings with { ClientPath = Path.Combine(directory, "proxmark3.exe") };
            viewModel.CurrentDumpFile = "";
            viewModel.ReloadRecentFilesCommand.Execute(null);

            var historyListed = viewModel.RecentFiles.Contains(historyFile, StringComparer.OrdinalIgnoreCase);
            Expect(log, "刷新历史列表不会选择旧 dump",
                historyListed && string.IsNullOrWhiteSpace(viewModel.CurrentDumpFile),
                $"历史文件已列出={historyListed}；当前 dump={(string.IsNullOrWhiteSpace(viewModel.CurrentDumpFile) ? "空" : "非空")}");
        }
        catch (Exception ex)
        {
            log.AppendLine($"FAIL 刷新历史 dump 列表：{ex.GetType().Name} {ex.Message}");
        }
        finally
        {
            service.Settings = originalSettings;
            if (File.Exists(historyFile)) File.Delete(historyFile);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }

    private static void RunParserChecks(StringBuilder log)
    {
        var realHwVersion = string.Join('\n',
        [
            "[+] Communicating with PM3 over USB-CDC",
            "[+] Max frame size: 624 bytes",
            "[+] Emulator memory: 8192 bytes",
            " [ Model ]",
            "  Firmware.................. PM3 GENERIC",
            " [ ARM ]",
            "  Bootrom.... github.com/rfidreadermaker/proxmark3-max-suspect 2024-11-27 11:24:34 77a02f3af",
            "  OS......... github.com/zzqsld/PM3Max-OpenFW/main/v4.23346 2026-11-24 22:03:13 8c21bec9f",
            " [ FPGA ]",
            "  FPGA firmware... chip mismatch",
            " [ Hardware ]",
            "  --= uC: AT91SAM7S512 Rev B"
        ]);

        var device = DeviceInfoParser.ParseHwVersion(realHwVersion, "v4.23346");
        Expect(log, "固件 tag", device.FirmwareTag == "v4.23346", device.FirmwareTag);
        Expect(log, "PM3Max 家族", device.IsPm3MaxFamily, device.Platform);
        Expect(log, "模拟器 8192", device.EmulatorMemoryBytes == 8192, device.EmulatorMemoryBytes?.ToString() ?? "null");
        Expect(log, "caps 匹配", device.CapabilitiesMatched == true, device.CapabilitiesText);

        var mismatch = DeviceInfoParser.ParseHwVersion(
            "[-] ERROR: Capabilities structure version sent by Proxmark3 is not the one expected by this client! (v10 != v11)",
            "v4.23346");
        Expect(log, "caps 不匹配可识别", mismatch.CapabilitiesMatched == false && mismatch.CapabilitiesVersion == 10, mismatch.CapabilitiesText);

        var card = CardParser.Parse14aReader(" UID: 04 a3 b2 c1\nATQA: 00 04\n SAK: 08 [2]\n");
        Expect(log, "14A UID 解析", card.Uid == "04A3B2C1", card.Uid ?? "null");
        Expect(log, "14A 型号猜测", card.TypeGuess?.StartsWith("M1", StringComparison.Ordinal) == true, card.TypeGuess);

        var search14a = CardParser.ParseHfSearch(string.Join('\n',
        [
            "[=] Searching for ISO14443-A tag...",
            "[+] Valid ISO 14443-A tag found",
            "[+]  UID: 11 22 33 44",
            "[+] ATQA: 00 04",
            "[+]  SAK: 08 [2]",
            "[+] Possible types:",
            "[+]     MIFARE Classic 1K",
            "[=] Searching for ISO15693 tag..."
        ]));
        Expect(log, "hf search 14A", search14a.Protocol.Contains("14443-A", StringComparison.Ordinal)
            && search14a.Uid == "11223344" && search14a.TypeGuess == "M1 1K",
            $"{search14a.Protocol} / {search14a.Uid} / {search14a.TypeGuess}");

        var search15 = CardParser.ParseHfSearch("[+] Valid ISO 15693 tag found\n[+] UID.... E0 04 01 27 4D 3A 4E 21\n[+] Hint: Try `hf 15` commands");
        Expect(log, "hf search ISO15693", search15.TypeGuess == "ISO 15693" && search15.Uid == "E00401274D3A4E21",
            $"{search15.TypeGuess} / {search15.Uid}");

        var searchFelica = CardParser.ParseHfSearch("[+] Valid ISO 18092 / FeliCa tag found\n[+] IDm: 01 02 03 04 05 06 07 08");
        Expect(log, "hf search FeliCa", searchFelica.TypeGuess == "ISO 18092 / FeliCa" && searchFelica.Uid == "0102030405060708",
            $"{searchFelica.TypeGuess} / {searchFelica.Uid}");

        var searchNone = CardParser.ParseHfSearch("[-] No known/supported 13.56 MHz tags found");
        Expect(log, "hf search 无卡", searchNone.Uid is null && searchNone.TypeGuess is null, $"{searchNone.Uid ?? "null"} / {searchNone.TypeGuess ?? "null"}");

        // 块 0 卡号 BCC：4A^F4^22^AE = 0x32。写卡门禁靠这个判定。
        var b0Ok = HexUtil.ToBytes("4AF422AE320004080000000000000000");
        var b0Bad = HexUtil.ToBytes("4AF422AE000004080000000000000000");
        var checkOk = MifareBlock0.Check(b0Ok);
        var checkBad = MifareBlock0.Check(b0Bad);
        Expect(log, "BCC 正确块 0 判定", checkOk is { Ok: true }, checkOk is null ? "null" : $"exp={checkOk.ExpectedBcc:X2} act={checkOk.ActualBcc:X2}");
        Expect(log, "BCC 错误识别期望值", checkBad is { Ok: false } && checkBad.ExpectedBcc == 0x32 && checkBad.ActualBcc == 0x00 && checkBad.UidPart == "4AF422AE",
            checkBad is null ? "null" : $"exp={checkBad.ExpectedBcc:X2} act={checkBad.ActualBcc:X2} uid={checkBad.UidPart}");
        var b0Fixed = MifareBlock0.Fix(b0Bad);
        Expect(log, "BCC 修复只改第 5 字节", b0Fixed[4] == 0x32 && b0Fixed[0] == 0x4A && b0Fixed[5] == 0x00 && HexUtil.ToHex(b0Fixed).Length == 32, HexUtil.ToHex(b0Fixed));
        // 7 字节卡号级联：0x88^01^02^03 = 0x88。
        var b0Ct = MifareBlock0.Check(HexUtil.ToBytes("88010203880004080000000000000000"));
        Expect(log, "7 字节级联 BCC", b0Ct is { Ok: true, CascadeTag: true } && b0Ct.ExpectedBcc == 0x88, b0Ct is null ? "null" : $"exp={b0Ct.ExpectedBcc:X2} cascade={b0Ct.CascadeTag}");
        Expect(log, "非法长度不挡写入", MifareBlock0.Check(HexUtil.ToBytes("4AF422AE")) is null, "not null");

        var keys = MifareKeyTableParser.Parse(" 004 | 019 | a0a1a2a3a4a5 | 1 | FFFFFFFFFFFF | 0 ");
        Expect(log, "密钥表解析", keys.Count == 1 && keys[0].Sector == 4 && keys[0].KeyA == "A0A1A2A3A4A5", $"count={keys.Count}");

        // 真机 hf mf chk 的原始行，带 [+] 标签；以前只测裸行，导致界面永远填不进密钥表。
        var tagged = MifareKeyTableParser.Parse(string.Join('\n',
        [
            "[+] -----+-----+--------------+---+--------------+----",
            "[+]  000 | 003 | FFFFFFFFFFFF | 1 | FFFFFFFFFFFF | 1 ",
            "[+]  002 | 011 | ------------ | 0 | ------------ | 0 ",
            "[+]  015 | 063 | 6741B1365916 | 1 | 6741B1365916 | 1 ",
            "[+] -----+-----+--------------+---+--------------+----",
            "[+] ( 0:Failed / 1:Success )",
            ""
        ]));
        Expect(log, "带标签的密钥表解析",
            tagged.Count == 3 && tagged[0].Sector == 0 && tagged[0].ResultA == 1
            && tagged[1].KeyA is null && tagged[1].ResultB == 0
            && tagged[2].Sector == 15 && tagged[2].KeyB == "6741B1365916",
            $"count={tagged.Count} / {string.Join(" ", tagged.Select(r => $"{r.Sector:D2}:{r.KeyA ?? "-"}:{r.ResultA}/{r.KeyB ?? "-"}:{r.ResultB}"))}");

        // hf mf info 的真机输出（卡片 7071E606，Gen1a 魔法卡 + 后门，静态 nonce）。
        var info = MfcInfoParser.Parse(string.Join('\n',
        [
            "[=] --- ISO14443-a Information -----------------------------",
            "[+]  UID: 70 71 E6 06",
            "[+] ATQA: 00 04",
            "[+]  SAK: 08 [2]",
            "[=] --- Keys Information",
            "[+] Sector 0 key A... FFFFFFFFFFFF",
            "[+] Sector 0 key B... FFFFFFFFFFFF",
            "[+] Sector 1 key A... 010203040506",
            "[+] Backdoor key..... A396EFA4E24F",
            "[+] Block 0.......... 7071E606F9080004048EEBC5FF3E8690 | bcdefghi",
            "[=] --- Fingerprint",
            "[+] Fudan based card",
            "[=] --- Magic Tag Information",
            "[+] Magic capabilities... Gen 1a",
            "[=] --- PRNG Information",
            "[+] Static nonce... yes"
        ]));
        Expect(log, "info UID/ATQA/SAK",
            info.Uid == "7071E606" && info.Atqa == "0004" && info.Sak == "08",
            $"{info.Uid} / {info.Atqa} / {info.Sak}");
        Expect(log, "info 扇区密钥",
            info.KnownKeys.TryGetValue(0, out var sec0) && sec0.KeyA == "FFFFFFFFFFFF"
            && info.KnownKeys.TryGetValue(1, out var sec1) && sec1.KeyA == "010203040506",
            string.Join(" ", info.KnownKeys.Select(kv => $"{kv.Key}:{kv.Value.KeyA ?? "-"}")));
        Expect(log, "info 后门密钥", info.BackdoorKey == "A396EFA4E24F", info.BackdoorKey ?? "null");
        Expect(log, "info 指纹 + Gen1a + 静态 nonce",
            info.Fingerprint == "Fudan based card" && info.Magic == MfcMagicKind.Gen1a && info.Nonce == MfcNonceKind.Static,
            $"{info.Fingerprint} / {info.MagicText} / {info.NonceText}");

        var rf08s = MfcInfoParser.Parse(string.Join('\n',
        [
            "[+]  UID: 04 4B 2A 3C 5D 6E 7F",
            "[=] --- Keys Information",
            "[+] Sector 0 key A... A0A1A2A3A4A5",
            "[=] --- Fingerprint",
            "[+] Fudan FM11RF08S 0490",
            "[=] --- Magic Tag Information",
            "[+] <n/a>",
            "[=] --- PRNG Information",
            "[+] Prng....... hard",
            "[+] Static enc nonce... yes"
        ]));
        Expect(log, "info FM11RF08S 分类",
            rf08s.Fingerprint?.Contains("RF08S", StringComparison.Ordinal) == true
            && rf08s.Magic == MfcMagicKind.None && rf08s.Prng == MfcPrngKind.Hard && rf08s.Nonce == MfcNonceKind.StaticEncrypted,
            $"{rf08s.Fingerprint} / {rf08s.MagicText} / {rf08s.PrngText} / {rf08s.NonceText}");

        var backdoorUnknown = MfcInfoParser.Parse("[+] Backdoor key..... detected but unknown!");
        Expect(log, "info 后门未知",
            backdoorUnknown.BackdoorKey is null && backdoorUnknown.BackdoorUnknown
            && !backdoorUnknown.BackdoorSameAsKnownKey,
            $"key={backdoorUnknown.BackdoorKey ?? "null"} unknown={backdoorUnknown.BackdoorUnknown}");

        var backdoorSame = MfcInfoParser.Parse("[+] Backdoor key..... same as key A/B");
        Expect(log, "info 后门 = 扇区 0 密钥",
            backdoorSame.BackdoorKey is null && backdoorSame.BackdoorSameAsKnownKey && !backdoorSame.BackdoorUnknown,
            $"same={backdoorSame.BackdoorSameAsKnownKey} unknown={backdoorSame.BackdoorUnknown}");

        // rdbl 的块行：trailer 行按 KeyA(6)+控制位(4)+KeyB(6) 排列，行尾 ascii 里可能带 |。
        var blockText = string.Join('\n',
        [
            "[usb] pm3 --> hf mf rdbl --blk 0 -c 4 -k A396EFA4E24F",
            "[+]  # | sector 00 / 0x00                                | ascii",
            "[+] ----+-------------------------------------------------+-----------------",
            "[+]   0 | 70 71 E6 06 F9 08 00 04 04 8E EB C5 FF 3E 86 90 | pq..|.....",
            "[+]   5 | 11 22 33 44 55 66 77 88 99 AA BB CC DD EE FF 00 | .\"3DUf.....",
            "[+]   7 | 0A0A0A0A0A0A FF 07 80 69 0B0B0B0B0B0B | ....bcdefghi.4"
        ]);
        var blockMap = MfcBlockParser.Parse(blockText);
        Expect(log, "rdbl 块行解析",
            blockMap.Count == 3 && blockMap[0][0] == 0x70 && blockMap[0][15] == 0x90
            && blockMap[5][1] == 0x22 && blockMap[7].Length == 16
            && HexUtil.ToHex(blockMap[7][..6]) == "0A0A0A0A0A0A"
            && HexUtil.ToHex(blockMap[7][10..]) == "0B0B0B0B0B0B",
            string.Join(" ", blockMap.Keys.OrderBy(k => k).Select(k => $"{k}:{HexUtil.ToHex(blockMap[k])[..8]}…")));

        var failText = MfcBlockParser.Parse("[usb] pm3 --> hf mf rdbl --blk 9 -c 4 -k A396EFA4E24F\n[-] Wrong key");
        Expect(log, "rdbl 失败不产块", failText.Count == 0, failText.Count.ToString());

        Expect(log, "流水线扇区/块号",
            MfcUnlockPipeline.SectorCount("Mini") == 5 && MfcUnlockPipeline.SectorCount("2K") == 32
            && MfcUnlockPipeline.SectorCount("4K") == 40 && MfcUnlockPipeline.SectorCount("1K") == 16
            && MfcUnlockPipeline.BlockCount("Mini") == 20 && MfcUnlockPipeline.BlockCount("1K") == 64
            && MfcUnlockPipeline.BlockCount("2K") == 128 && MfcUnlockPipeline.BlockCount("4K") == 256
            && MfcUnlockPipeline.TrailerBlock(0) == 3 && MfcUnlockPipeline.TrailerBlock(15) == 63
            && MfcUnlockPipeline.TrailerBlock(32) == 143,
            $"{MfcUnlockPipeline.TrailerBlock(0)}/{MfcUnlockPipeline.TrailerBlock(15)}/{MfcUnlockPipeline.TrailerBlock(32)}");
        Expect(log, "流水线步骤数", MfcUnlockPipeline.StepNames.Length == 11, MfcUnlockPipeline.StepNames.Length.ToString());

        var tableText = MfcUnlockPipeline.FormatKeyTable(new Dictionary<int, (string?, string?)>
        {
            [0] = ("FFFFFFFFFFFF", "FF078069"),
            [15] = (null, "6741B1365916")
        });
        var tableBack = MifareKeyTableParser.Parse(tableText);
        Expect(log, "流水线密钥表回读",
            tableBack.Count == 2 && tableBack[0].Sector == 0 && tableBack[0].KeyA == "FFFFFFFFFFFF"
            && tableBack[1].Sector == 15 && tableBack[1].KeyA is null && tableBack[1].KeyB == "6741B1365916"
            && tableBack[1].ResultA == 0 && tableBack[1].ResultB == 1,
            tableText.Replace('\n', ' '));

        var mfu = AdvancedCardParser.ParseMfuInfo(string.Join('\n',
        [
            "[+] TYPE: NTAG 213 144bytes (NT2H1311G0DU)",
            "[+] UID: 04 12 34 56 78 90 80",
            "[+] Lock: 00 00 - 0000000000000000",
            "[+] OTP: 00 00 00 00 - 00000000000000000000000000000000",
            "[=] --- Tag Version",
            "[+] Raw bytes: 00 04 04 02 01 00 0F 03",
            "[+] Size: 144 bytes (36 pages)",
            "[=] --- Tag Signature",
            "[+] Signature verification: successful",
            "[=] --- Counter",
            "[+] [02]: 000000",
            "[+] Capability Container: E1 10 12 00",
            "[+] 12: Physical Memory Size: 144 bytes"
        ]));
        Expect(log, "mfu info 型号/UID/签名/CC",
            mfu.Type == "NTAG 213 144bytes (NT2H1311G0DU)" && mfu.Uid == "04123456789080"
            && mfu.Size?.StartsWith("144 bytes", StringComparison.Ordinal) == true
            && mfu.Signature == "successful" && mfu.Counter == "000000"
            && mfu.NdefContainer == "E1 10 12 00" && mfu.NdefMemory == "144 bytes",
            $"{mfu.Type} / {mfu.Uid} / sig={mfu.Signature} / cc={mfu.NdefContainer} / mem={mfu.NdefMemory}");

        var mfuBlocks = AdvancedCardParser.ParseMfuBlocks(string.Join('\n',
        [
            "[=] Page 4 / 0x04",
            "[+]   4/0x04 | 11 22 33 44 | ....",
            "[+]   5/0x05 | 55 66 77 88 | ...."
        ]));
        Expect(log, "mfu 块行解析",
            mfuBlocks.Count == 2 && mfuBlocks[4] == "11223344" && mfuBlocks[5] == "55667788",
            string.Join(" ", mfuBlocks.Select(kv => $"{kv.Key}:{kv.Value}")));

        var felica = AdvancedCardParser.ParseFelicaInfo(string.Join('\n',
        [
            "[+] --- Tag Information ---------------------------",
            "[+] Primary IDm.... 01 02 03 04 05 06 07 08",
            "[+]   Code......... 00 01 ( Sony )",
            "[+]   NFCID2.......     01 02 03 04 05 06 07 08",
            "[+]   Mfg date.....     2014-05-10",
            "[+] PMM............ 01 02 03 04 05 06 07 08",
            "[+]   IC code...... 01 2B ( RC-S966 )",
            "[+]   MRT..........     00 00",
            "[+]     System Code.... 0003"
        ]));
        Expect(log, "felica info IDm/Code/系统码",
            felica.HasCard && felica.Idm == "0102030405060708" && felica.Code == "0001"
            && felica.MfgDate == "2014-05-10" && felica.SystemCodes.SequenceEqual(["0003"])
            && felica.IcCode?.Contains("RC-S966", StringComparison.Ordinal) == true,
            $"{felica.Idm} / {felica.Code} / {felica.MfgDate} / {string.Join(",", felica.SystemCodes)} / {felica.IcCode}");

        var felicaBlocks = AdvancedCardParser.ParseFelicaBlocks("[=]   0001 | 11 22 33 44 55 66 77 88 99 AA BB CC DD EE FF 00");
        Expect(log, "felica 块行解析",
            felicaBlocks.Count == 1 && felicaBlocks[1] == "112233445566778899AABBCCDDEEFF00",
            felicaBlocks.Count == 0 ? "无" : felicaBlocks[1]);

        var emrtd = AdvancedCardParser.ParseEmrtdInfo(string.Join('\n',
        [
            "[+] Communication standard... ISO/IEC 14443(B)",
            "[+] Authentication........... Not enforced",
            "[+] PACE..................... Available",
            "[+] Authentication result.... Successful",
            "[+] Session.................. PACE ( CAN )",
            "[=] --- EF_DG1",
            "[+] Document Type............ Passport",
            "[+] Document Form Factor..... TD3",
            "[+] Issuing state............ CHN",
            "[+] Nationality.............. CHN",
            "[+] Legal Name............... ZHANG<SAN",
            "[+] Document Number.......... E12345678",
            "[+] Date of birth............ 1990-01-01",
            "[+] Legal Sex Marker......... M",
            "[+] Date of expiry........... 2030-01-01",
            "[-] DG2 check digit is invalid"
        ]));
        Expect(log, "emrtd info 身份字段",
            emrtd.HasIdentity && emrtd.Name == "ZHANG<SAN" && emrtd.DocumentNumber == "E12345678"
            && emrtd.DocumentType == "Passport" && emrtd.DateOfBirth == "1990-01-01"
            && emrtd.DateOfExpiry == "2030-01-01" && emrtd.AuthResult == "Successful"
            && emrtd.Session == "PACE ( CAN )" && emrtd.Warnings.Count == 1,
            $"{emrtd.Name} / {emrtd.DocumentNumber} / {emrtd.AuthResult} / warnings={emrtd.Warnings.Count}");

        var seos = AdvancedCardParser.ParseSeosInfo(string.Join('\n',
        [
            "[+] Selected ADF..................... A0000004400001010001",
            "[+] algoIdCipher (Encryption)........ 9 (AES-128)",
            "[+] algoIdHash (MAC)................. 9 (AES-CMAC)",
            "[+] Static Response Detected......... 0123456789ABCDEF",
            "[+] RND.ICC.......................... 0123456789ABCDEF",
            "[+] Diversifier...................... 01020304050607",
            "[+] Tag.............................. 01",
            "[+] Value............................ 11223344",
            "[+] Response Code.................... 9000",
            "[-] Likely wrong Auth Key"
        ]));
        Expect(log, "seos 解析 ADF/算法/RND/PACS/错误",
            seos.HasData && seos.SelectedAdf == "A0000004400001010001"
            && seos.Encryption?.Contains("AES-128", StringComparison.Ordinal) == true
            && seos.RandomIcc == "0123456789ABCDEF" && seos.PacsValue == "11223344"
            && seos.ResponseCode == "9000" && seos.Errors.Count == 1,
            $"{seos.SelectedAdf} / {seos.Encryption} / {seos.RandomIcc} / {seos.PacsValue} / errors={seos.Errors.Count}");

        var fmcosInfo = AdvancedCardParser.ParseFmcosInfo(string.Join('\n',
        [
            "[+] SELECT MF (3F00) OK",
            "[=] FCI: 6F 1A 84 0E 31 50 41 59",
            "[=] DF Name (84): 315041592E5359532E4444463031 ( 1PAY.SYS.DDF01 )",
            "[=] SFI (88): 01",
            "[=] Issuer ID (9F0C): 1234",
            "[=] SW: 9000 - Success"
        ]));
        Expect(log, "fmcos info 主文件/DF/发卡行",
            fmcosInfo.MasterFileSelected && fmcosInfo.DfName?.Contains("1PAY", StringComparison.Ordinal) == true
            && fmcosInfo.IssuerId == "1234" && fmcosInfo.Sfi == "01" && fmcosInfo.StatusWord == "9000 - Success",
            $"{fmcosInfo.MasterFileSelected} / {fmcosInfo.DfName} / {fmcosInfo.IssuerId} / {fmcosInfo.StatusWord}");

        var balances = AdvancedCardParser.ParseFmcosBalances("[+] Balance (wallet): 12345 (0x00003039)");
        Expect(log, "fmcos 余额解析",
            balances.Count == 1 && balances[0].Type == "wallet" && balances[0].Amount == 12345 && balances[0].Hex == "00003039",
            balances.Count == 0 ? "无" : $"{balances[0].Type} {balances[0].Amount} 0x{balances[0].Hex}");

        var history = AdvancedCardParser.ParseFmcosHistory(
            "[=]  1 | 2024-05-01 | 12:30:45 | WL purchase  |         100 |        0 | 000001 | 01 02 03 04 05 06");
        Expect(log, "fmcos 流水行解析",
            history.Count == 1 && history[0].Record == 1 && history[0].Date == "2024-05-01"
            && history[0].Amount == "100" && history[0].Terminal == "01 02 03 04 05 06",
            history.Count == 0 ? "无" : $"{history[0].Record} {history[0].Date} {history[0].Type} {history[0].Amount}");
    }

    private static void RunDumpChecks(StringBuilder log)
    {
        var dir = Path.Combine(Path.GetTempPath(), "proxpocket-dumpcheck");
        Directory.CreateDirectory(dir);

        var dump = new CardDumpData { Protocol = "MIFARE", Uid = "A51FA6FD", Atqa = "0004", Sak = "08" };
        var expectedA = new Dictionary<int, string>();
        var expectedB = new Dictionary<int, string>();
        for (var s = 0; s < 16; s++)
        {
            var keyA = string.Concat(Enumerable.Repeat(s.ToString("X2"), 6));
            var keyB = string.Concat(Enumerable.Repeat((200 + s).ToString("X2"), 6));
            expectedA[s] = keyA;
            expectedB[s] = keyB;
            for (var b = 0; b < 3; b++)
            {
                dump.Blocks.Add(s == 0 && b == 0
                    ? HexUtil.ToBytes("A51FA6FDE1080004048EEBC5FF3E8690")
                    : Enumerable.Repeat((byte)s, 16).ToArray());
            }
            dump.Blocks.Add(HexUtil.ToBytes(keyA + "FF078069" + keyB));
            dump.SectorKeys[s] = (keyA, keyB, "FF078069");
        }

        var jsonPath = Path.Combine(dir, "hf-mf-A51FA6FD-dump.json");
        var emlPath = Path.Combine(dir, "hf-mf-A51FA6FD-dump.eml");
        var binPath = Path.Combine(dir, "hf-mf-A51FA6FD-dump.bin");
        var keyPath = Path.Combine(dir, "hf-mf-A51FA6FD-key.bin");

        DumpService.SaveMifareJson(jsonPath, dump);
        DumpService.SaveKeyBin(keyPath, dump);
        File.WriteAllLines(emlPath, dump.Blocks.Select(b => HexUtil.ToHex(b)));
        DumpService.SaveMifareBin(binPath, dump);

        foreach (var (label, path) in new[] { ("json", jsonPath), ("eml", emlPath), ("bin", binPath) })
        {
            var back = DumpService.Load(path, "MIFARE");
            var keysOk = back.SectorKeys.Count == 16
                        && expectedA.All(kv => kv.Key < back.SectorKeys.Count
                                               && string.Equals(back.SectorKeys[kv.Key].KeyA, kv.Value, StringComparison.OrdinalIgnoreCase))
                        && expectedB.All(kv => kv.Key < back.SectorKeys.Count
                                               && string.Equals(back.SectorKeys[kv.Key].KeyB, kv.Value, StringComparison.OrdinalIgnoreCase));
            Expect(log, $"{label} 密钥+UID 往返", keysOk && back.Blocks.Count == 64 && back.Uid == "A51FA6FD",
                $"keys={back.SectorKeys.Count} blocks={back.Blocks.Count} uid={back.Uid ?? "null"}");
        }

        Expect(log, "key.bin 识别为密钥文件", DumpService.IsKeyBin(keyPath), keyPath);
        var keyBack = DumpService.LoadKeyBin(keyPath);
        Expect(log, "key.bin 密钥往返",
            string.Equals(keyBack.SectorKeys[7].KeyA, expectedA[7], StringComparison.OrdinalIgnoreCase)
            && string.Equals(keyBack.SectorKeys[7].KeyB, expectedB[7], StringComparison.OrdinalIgnoreCase)
            && keyBack.Uid == "A51FA6FD",
            $"{keyBack.SectorKeys.Count} 组 / uid={keyBack.Uid ?? "null"}");

        Expect(log, "优先选 dump 不选 key.bin",
            DumpService.PickDumpFile([keyPath, binPath, jsonPath], "A51FA6FD") == jsonPath,
            DumpService.PickDumpFile([keyPath, binPath, jsonPath], "A51FA6FD") ?? "null");

        var legacy = LegacyKeyStore.Scan();
        log.AppendLine($"INFO 旧客户端密钥扫描：{legacy.Summary}；目录缺失 {legacy.MissingRoots.Count} 个");
    }

    private static void RunPipelineChecks(StringBuilder log)
    {
        var root = Path.Combine(Path.GetTempPath(), "proxpocket-pipelinecheck");
        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
        catch
        {
        }
        Directory.CreateDirectory(root);

        // 1. 全加密 + 明文后门：chk 一个都试不出来，靠后门 rdbl -c 4 整卡直读（用户那张 7071E606 的同类卡）。
        var backdoorCard = new SimulatedCardTransport(
            uid: "7071E606", backdoor: "A396EFA4E24F", backdoorUnknown: false, magic: false,
            staticNonce: true, normalNonce: false, weakPrng: false, darksideKey: null, chkSectors: []);
        var backdoorRun = RunPipeline(log, root, "backdoor", backdoorCard, [], allowSlow: true, allowDarkside: true);
        Expect(log, "后门卡 后门直读成功", backdoorRun.Steps[3].Status == UnlockStepStatus.Ok, $"{backdoorRun.Steps[3].Status} {backdoorRun.Steps[3].Detail}");
        Expect(log, "后门卡 16/16 扇区", backdoorRun.SolvedSectors == 16, $"{backdoorRun.SolvedSectors}/{backdoorRun.TotalSectors}");
        Expect(log, "后门卡 不跑 dump 命令", backdoorRun.Steps[10].Status == UnlockStepStatus.Skipped, backdoorRun.Steps[10].Detail);
        CheckBackdoorDump(log, "后门卡 dump 回读", backdoorRun.DumpPath, backdoorCard);

        // 2. 全加密无漏洞 + 弱 PRNG：没有已知密钥，darkside 撬出扇区 0 后 nested 链补全。
        var sector0A = SimulatedCardTransport.KeyAOf(0);
        var weakCard = new SimulatedCardTransport(
            uid: "11223344", backdoor: null, backdoorUnknown: false, magic: false,
            staticNonce: false, normalNonce: true, weakPrng: true, darksideKey: sector0A, chkSectors: []);
        var weakRun = RunPipeline(log, root, "weak", weakCard, [], allowSlow: true, allowDarkside: true);
        Expect(log, "无漏洞卡 darkside 成功", weakRun.Steps[8].Status == UnlockStepStatus.Ok, $"{weakRun.Steps[8].Status} {weakRun.Steps[8].Detail}");
        Expect(log, "无漏洞卡 16/16 扇区", weakRun.SolvedSectors == 16, $"{weakRun.SolvedSectors}/{weakRun.TotalSectors}");
        Expect(log, "无漏洞卡 dump 完成", weakRun.Steps[10].Status == UnlockStepStatus.Ok && weakRun.DumpPath is not null,
            $"{(weakRun.DumpPath is null ? "null" : Path.GetFileName(weakRun.DumpPath))} {weakRun.Steps[10].Detail}");

        // 3. 半加密无漏洞卡：密钥库命中前 4 个扇区，staticnested 报普通 nonce，nested 逐扇区补全。
        var halfCard = new SimulatedCardTransport(
            uid: "55667788", backdoor: null, backdoorUnknown: false, magic: false,
            staticNonce: false, normalNonce: true, weakPrng: true, darksideKey: null, chkSectors: [0, 1, 2, 3]);
        var halfCandidates = Enumerable.Range(0, 4)
            .SelectMany(s => new[] { SimulatedCardTransport.KeyAOf(s), SimulatedCardTransport.KeyBOf(s) })
            .ToList();
        var halfRun = RunPipeline(log, root, "half", halfCard, halfCandidates, allowSlow: true, allowDarkside: true);
        Expect(log, "半加密卡 staticnested 识别普通 nonce",
            halfRun.Steps[4].Status == UnlockStepStatus.Skipped && halfRun.Steps[4].Detail.Contains("Normal nonce"),
            $"{halfRun.Steps[4].Status} {halfRun.Steps[4].Detail}");
        Expect(log, "半加密卡 nested 补全", halfRun.Steps[5].Status == UnlockStepStatus.Ok, $"{halfRun.Steps[5].Status} {halfRun.Steps[5].Detail}");
        Expect(log, "半加密卡 16/16 + dump", halfRun.SolvedSectors == 16 && halfRun.DumpPath is not null,
            $"{halfRun.SolvedSectors}/{halfRun.TotalSectors} {(halfRun.DumpPath is null ? "null" : Path.GetFileName(halfRun.DumpPath))}");

        // 4. Gen1a 魔法卡：cgetblk 成功即整卡免密钥直读，不需要任何密钥。
        var magicCard = new SimulatedCardTransport(
            uid: "A1B2C3D4", backdoor: null, backdoorUnknown: false, magic: true,
            staticNonce: true, normalNonce: false, weakPrng: false, darksideKey: null, chkSectors: []);
        var magicRun = RunPipeline(log, root, "magic", magicCard, [], allowSlow: true, allowDarkside: true);
        Expect(log, "魔法卡免密钥直读", magicRun.Steps[1].Status == UnlockStepStatus.Ok, $"{magicRun.Steps[1].Status} {magicRun.Steps[1].Detail}");
        Expect(log, "魔法卡 16/16 + dump", magicRun.SolvedSectors == 16 && magicRun.DumpPath is not null,
            $"{magicRun.SolvedSectors}/{magicRun.TotalSectors} {(magicRun.DumpPath is null ? "null" : Path.GetFileName(magicRun.DumpPath))}");
        Expect(log, "魔法卡不重复 dump 命令", magicRun.Steps[10].Status == UnlockStepStatus.Skipped, magicRun.Steps[10].Detail);

        // 5. 后门未知 + 半加密：先 nested --tblk 0 --tc 4 反推后门密钥，再整卡直读。
        var unknownCard = new SimulatedCardTransport(
            uid: "90ABCDEF", backdoor: "518B3354E760", backdoorUnknown: true, magic: false,
            staticNonce: false, normalNonce: true, weakPrng: true, darksideKey: null, chkSectors: [0]);
        var unknownCandidates = new List<string> { SimulatedCardTransport.KeyAOf(0), SimulatedCardTransport.KeyBOf(0) };
        var unknownRun = RunPipeline(log, root, "unknown", unknownCard, unknownCandidates, allowSlow: true, allowDarkside: true);
        Expect(log, "后门未知 反推并直读",
            unknownRun.Steps[3].Status == UnlockStepStatus.Ok && unknownRun.Steps[3].Detail.Contains("后门直读"),
            $"{unknownRun.Steps[3].Status} {unknownRun.Steps[3].Detail}");
        Expect(log, "后门未知 16/16 扇区", unknownRun.SolvedSectors == 16, $"{unknownRun.SolvedSectors}/{unknownRun.TotalSectors}");
        CheckBackdoorDump(log, "后门未知 dump 回读", unknownRun.DumpPath, unknownCard);
    }

    private static MfcUnlockResult RunPipeline(
        StringBuilder log,
        string root,
        string tag,
        SimulatedCardTransport transport,
        IReadOnlyList<string> candidateKeys,
        bool allowSlow,
        bool allowDarkside)
    {
        var dir = Path.Combine(root, tag);
        Directory.CreateDirectory(dir);
        using var service = new Pm3Service();
        service.SetTransport(transport);
        var options = new UnlockOptions
        {
            Size = "1K",
            CandidateKeys = candidateKeys,
            OutputDirectory = dir,
            AllowSlowAttacks = allowSlow,
            AllowDarkside = allowDarkside
        };

        var result = Task.Run(() => new MfcUnlockPipeline(service).RunAsync(options, null, CancellationToken.None))
            .GetAwaiter().GetResult();
        log.AppendLine($"INFO [{tag}] {result.SolvedSectors}/{result.TotalSectors} 扇区，dump={Path.GetFileName(result.DumpPath ?? "无")}");
        foreach (var step in result.Steps)
        {
            log.AppendLine($"      {step.Index + 1:D2} [{step.Status}] {step.Name}：{step.Detail}");
        }
        return result;
    }

    private static void CheckBackdoorDump(StringBuilder log, string name, string? dumpPath, SimulatedCardTransport card)
    {
        if (dumpPath is null)
        {
            Expect(log, name, false, "没有 dump 文件");
            return;
        }

        var dump = DumpService.Load(dumpPath, "MIFARE");
        var keysOk = dump.Blocks.Count == 64 && dump.SectorKeys.Count == 16
                     && string.Equals(dump.SectorKeys[0].KeyB, SimulatedCardTransport.KeyBOf(0), StringComparison.OrdinalIgnoreCase)
                     && string.Equals(dump.SectorKeys[15].KeyA, SimulatedCardTransport.KeyAOf(15), StringComparison.OrdinalIgnoreCase);
        var dataOk = dump.Blocks[8].All(b => b == 0x12) && dump.Uid == card.Uid;
        Expect(log, name, keysOk && dataOk,
            $"{dump.Blocks.Count} 块 / {dump.SectorKeys.Count} 组 / uid={dump.Uid ?? "null"} / block8={HexUtil.ToHex(dump.Blocks[8][..2])}…");
    }

    /// <summary>
    /// 模拟一张 1K MIFARE 卡：info 文本、chk 密钥表、nested/darkside 结果、rdbl 块行、dump 文件全部按真机格式回放。
    /// 用途是在没有读卡器的情况下自检整条解密流水线（--selftest）。
    /// </summary>
    private sealed class SimulatedCardTransport : IPm3Transport
    {
        private static readonly string[] KeyAValues = Enumerable.Range(0, 16).Select(s => $"A0{s:D2}01020304").ToArray();
        private static readonly string[] KeyBValues = Enumerable.Range(0, 16).Select(s => $"B0{s:D2}05060708").ToArray();

        private readonly List<byte[]> _blocks = [];
        private readonly HashSet<int> _chkSectors;
        private readonly string? _backdoor;
        private readonly bool _backdoorUnknown;
        private readonly bool _magic;
        private readonly bool _normalNonce;
        private readonly bool _staticNonce;
        private readonly bool _weakPrng;
        private readonly string? _darksideKey;

        public SimulatedCardTransport(
            string uid,
            string? backdoor,
            bool backdoorUnknown,
            bool magic,
            bool staticNonce,
            bool normalNonce,
            bool weakPrng,
            string? darksideKey,
            int[] chkSectors)
        {
            Uid = uid;
            _backdoor = backdoor;
            _backdoorUnknown = backdoorUnknown;
            _magic = magic;
            _staticNonce = staticNonce;
            _normalNonce = normalNonce;
            _weakPrng = weakPrng;
            _darksideKey = darksideKey;
            _chkSectors = [.. chkSectors];

            var uidBytes = HexUtil.ToBytes(uid);
            for (var block = 0; block < 64; block++)
            {
                var sector = block / 4;
                if (block % 4 == 3)
                {
                    _blocks.Add(HexUtil.ToBytes(KeyAOf(sector) + "FF078069" + KeyBOf(sector)));
                }
                else if (block == 0)
                {
                    var bytes = new byte[16];
                    uidBytes.CopyTo(bytes, 0);
                    bytes[4] = 0xF9;
                    bytes[5] = 0x08;
                    bytes[6] = 0x00;
                    bytes[7] = 0x04;
                    for (var i = 8; i < 16; i++) bytes[i] = (byte)(0xB0 + i);
                    _blocks.Add(bytes);
                }
                else
                {
                    _blocks.Add(Enumerable.Repeat((byte)(0x10 + sector), 16).ToArray());
                }
            }
        }

        public string Uid { get; }

        public static string KeyAOf(int sector) => KeyAValues[sector];

        public static string KeyBOf(int sector) => KeyBValues[sector];

        public bool IsOpen => true;

        public event EventHandler<LogLine>? LogReceived
        {
            add { }
            remove { }
        }

        public Task<Pm3CommandResult> ConnectProbeAsync(CancellationToken cancellationToken, bool waitForPort = false)
            => Task.FromResult(Result("hw version", Ok("[+] simulated card")));

        public Task<Pm3CommandResult> RunAsync(string command, CancellationToken cancellationToken, int timeoutSeconds = 120)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var lines = new List<LogLine>();
            foreach (var part in command.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                lines.AddRange(Respond(part));
            }
            return Task.FromResult(Result(command, [.. lines]));
        }

        public void Close()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private IEnumerable<LogLine> Respond(string command)
        {
            if (command.StartsWith("hf mf info", StringComparison.OrdinalIgnoreCase)) return InfoLines();
            if (command.StartsWith("hf mf cgetblk", StringComparison.OrdinalIgnoreCase))
                return _magic ? BlockLines(IntArg(command, "--blk")) : [Bad("[-] Auth error, card is not magic")];
            if (command.StartsWith("hf mf csave", StringComparison.OrdinalIgnoreCase))
            {
                var baseName = TextArg(command, "-f");
                if (baseName is null) return [Bad("[-] missing -f")];
                WriteDump(baseName);
                return [Ok($"[+] saved {baseName}.bin"), Ok($"[+] saved {baseName}.json")];
            }
            if (command.StartsWith("hf mf chk", StringComparison.OrdinalIgnoreCase)) return ChkLines(command);
            if (command.StartsWith("hf mf staticnested", StringComparison.OrdinalIgnoreCase))
                return _normalNonce ? [Ok("[+] Normal nonce detected. Use nested instead.")] : KeyTableLines(null);
            if (command.StartsWith("hf mf nested", StringComparison.OrdinalIgnoreCase)) return NestedLines(command);
            if (command.StartsWith("hf mf rdbl", StringComparison.OrdinalIgnoreCase)) return RdblLines(command);
            if (command.StartsWith("hf mf brute", StringComparison.OrdinalIgnoreCase)) return [Ok("[+] no weak KDF key found")];
            if (command.StartsWith("hf mf darkside", StringComparison.OrdinalIgnoreCase))
                return _weakPrng && _darksideKey is not null
                    ? [Ok($"[+] found valid key [ {_darksideKey} ]")]
                    : [Bad("[-] darkside failed")];
            if (command.StartsWith("hf mf dump", StringComparison.OrdinalIgnoreCase))
            {
                var baseName = TextArg(command, "-f");
                var keyPath = TextArg(command, "-k");
                if (baseName is null) return [Bad("[-] missing -f")];
                // 真机不给 -k 会去找 hf-mf-<uid>-key.bin，找不到就报 can't find（“提示没有找到”的根源）。
                if (keyPath is null || !File.Exists(keyPath)) return [Bad($"[-] Error - can't find {keyPath ?? "hf-mf-key.bin"}")];
                WriteDump(baseName);
                return [Ok($"[+] saved {baseName}.bin"), Ok($"[+] saved {baseName}.json")];
            }
            if (command.StartsWith("hf mf sen", StringComparison.OrdinalIgnoreCase)) return [Bad("[-] sen: card is not FM11RF08S")];
            return [new LogLine($"[!] simulated: {command}", Pm3OutputKind.Warning, DateTime.Now)];
        }

        private IEnumerable<LogLine> InfoLines()
        {
            yield return Ok("[=] --- ISO14443-a Information -----------------------------");
            yield return Ok($"[+]  UID: {string.Join(' ', _blocks[0][..4].Select(b => b.ToString("X2")))}");
            yield return Ok("[+] ATQA: 00 04");
            yield return Ok("[+]  SAK: 08 [2]");
            if (_backdoor is not null)
            {
                yield return Ok($"[+] Backdoor key..... {_backdoor}");
            }
            else if (_backdoorUnknown)
            {
                yield return Ok("[+] Backdoor key..... detected but unknown!");
            }
            yield return Ok("[=] --- Fingerprint");
            yield return Ok("[+] Fudan based card");
            yield return Ok("[=] --- Magic Tag Information");
            yield return Ok(_magic ? "[+] Magic capabilities... Gen 1a" : "[+] <n/a>");
            yield return Ok("[=] --- PRNG Information");
            yield return Ok(_weakPrng ? "[+] Prng....... weak" : "[+] Prng....... hard");
            if (_staticNonce)
            {
                yield return Ok("[+] Static nonce... yes");
            }
        }

        private IEnumerable<LogLine> ChkLines(string command)
        {
            var candidates = AllKeyArgs(command);
            for (var sector = 0; sector < 16; sector++)
            {
                var a = _chkSectors.Contains(sector) && candidates.Contains(KeyAOf(sector)) ? KeyAOf(sector) : "------------";
                var b = _chkSectors.Contains(sector) && candidates.Contains(KeyBOf(sector)) ? KeyBOf(sector) : "------------";
                var ra = a == "------------" ? 0 : 1;
                var rb = b == "------------" ? 0 : 1;
                yield return Ok($"[+] {sector,3:D3} | {MfcUnlockPipeline.TrailerBlock(sector),3:D3} | {a} | {ra} | {b} | {rb} ");
            }
        }

        private IEnumerable<LogLine> KeyTableLines(string? only)
        {
            for (var sector = 0; sector < 16; sector++)
            {
                yield return Ok($"[+] {sector,3:D3} | {MfcUnlockPipeline.TrailerBlock(sector),3:D3} | {KeyAOf(sector)} | 1 | {KeyBOf(sector)} | 1 ");
            }
        }

        private IEnumerable<LogLine> NestedLines(string command)
        {
            if (IntArg(command, "--tc") == 4)
            {
                if (_backdoor is null) return [Bad("[-] target key type not found")];
                if (_staticNonce) return [Bad("[-] Static nonce detected. Quitting...")];
                return [Ok($"[+] Target block    0 key type 04 -- found valid key [ {_backdoor} ]")];
            }

            if (_staticNonce) return [Bad("[-] Static nonce detected. Quitting...")];
            var target = IntArg(command, "--tblk");
            if (target < 0) return [Bad("[-] Wrong nested arguments")];
            var sector = target / 4;
            var key = HasFlag(command, "--tb") ? KeyBOf(sector) : KeyAOf(sector);
            return [Ok($"[+] Target block {target,4} key type 60 -- found valid key [ {key} ]")];
        }

        private IEnumerable<LogLine> RdblLines(string command)
        {
            var block = IntArg(command, "--blk");
            var keyType = IntArg(command, "-c");
            var key = TextArg(command, "-k");
            if (block < 0 || block >= _blocks.Count || key is null) return [Bad("[-] Wrong rdbl arguments")];
            var sector = block / 4;
            var accepted = keyType switch
            {
                0 => string.Equals(key, KeyAOf(sector), StringComparison.OrdinalIgnoreCase),
                1 => string.Equals(key, KeyBOf(sector), StringComparison.OrdinalIgnoreCase),
                4 or 5 => _backdoor is not null && string.Equals(key, _backdoor, StringComparison.OrdinalIgnoreCase),
                _ => false
            };
            return accepted ? BlockLines(block) : [Bad($"[-] Auth error on block {block}")];
        }

        private IEnumerable<LogLine> BlockLines(int block)
        {
            if (block < 0 || block >= _blocks.Count) return [Bad("[-] block out of range")];
            var ascii = new string(_blocks[block].Select(b => b >= 0x20 && b < 0x7F ? (char)b : '.').ToArray());
            return [Ok($"[+] {block,3:D3} | {HexUtil.Pretty(_blocks[block])} | {ascii}")];
        }

        private void WriteDump(string baseName)
        {
            var dump = new CardDumpData { Protocol = "MIFARE" };
            foreach (var block in _blocks) dump.Blocks.Add(block);
            dump.Uid = HexUtil.ToHex(_blocks[0][..4]);
            dump.Sak = HexUtil.ToHex(_blocks[0][5..6]);
            dump.Atqa = HexUtil.ToHex(_blocks[0][6..8]);
            for (var sector = 0; sector < 16; sector++)
            {
                dump.SectorKeys[sector] = (KeyAOf(sector), KeyBOf(sector), "FF078069");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(baseName))!);
            DumpService.SaveMifareBin(baseName + ".bin", dump);
            DumpService.SaveMifareJson(baseName + ".json", dump);
        }

        private static List<string> AllKeyArgs(string command)
        {
            var keys = new List<string>();
            var index = 0;
            while ((index = command.IndexOf("-k ", index, StringComparison.Ordinal)) >= 0)
            {
                var rest = command[(index + 3)..].TrimStart();
                var space = rest.IndexOf(' ');
                var token = (space < 0 ? rest : rest[..space]).Trim();
                if (token.Length == 12 && token.All(Uri.IsHexDigit)) keys.Add(token.ToUpperInvariant());
                index += 3;
            }
            return keys;
        }

        private static string? TextArg(string command, string flag)
        {
            var index = command.IndexOf(flag + " ", StringComparison.Ordinal);
            if (index < 0) return null;
            var rest = command[(index + flag.Length)..].TrimStart();
            if (rest.StartsWith('"'))
            {
                var end = rest.IndexOf('"', 1);
                return end > 0 ? rest[1..end] : null;
            }
            var space = rest.IndexOf(' ');
            return space < 0 ? rest : rest[..space];
        }

        private static int IntArg(string command, string flag)
        {
            var text = TextArg(command, flag);
            return int.TryParse(text, out var value) ? value : -1;
        }

        private static bool HasFlag(string command, string flag)
            => (" " + command + " ").Contains(" " + flag + " ", StringComparison.Ordinal);

        private static Pm3CommandResult Result(string command, params LogLine[] lines)
            => new(command, 0, true, lines);

        private static LogLine Ok(string text) => new(text, Pm3OutputKind.Normal, DateTime.Now);

        private static LogLine Bad(string text) => new(text, Pm3OutputKind.Error, DateTime.Now);
    }

    private static void Expect(StringBuilder log, string name, bool ok, string? actual)
    {
        log.AppendLine($"{(ok ? "OK  " : "FAIL")} {name}: {actual}");
    }
}

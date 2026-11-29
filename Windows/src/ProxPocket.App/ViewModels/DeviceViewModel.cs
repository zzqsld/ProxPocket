using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;
using ProxPocket.Core.Transport;

namespace ProxPocket.App.ViewModels;

public sealed class DeviceViewModel : PageViewModelBase
{
    private string _clientPath = "";
    private string _port = "";
    private string _outputFolder = "";
    private bool _useFakeTransport;
    private bool _allowWriteCommands = true;
    private bool _autoConnect = true;
    private bool _verboseConnectOutput;
    private int _timeoutSeconds = 120;
    private string _deviceText = "未连接";
    private string _clientText = "未知";
    private string _clientArtifactInfo = "尚未计算客户端 SHA-256；点击“探测版本”进行检查。";
    private string _status = "选择客户端与 COM 口后点击连接；没有设备时可勾选模拟模式体验界面。";

    public DeviceViewModel(Pm3Service service) : base(service)
    {
        RefreshPorts();
        BrowseClientCommand = new AsyncRelayCommand(() => BrowseClient());
        ConnectCommand = new AsyncRelayCommand(() => Connect());
        ProbeClientCommand = new AsyncRelayCommand(() => ProbeClient());
        ExportDiagnosticsCommand = new AsyncRelayCommand(() => ExportDiagnostics());
        DisconnectCommand = new RelayCommand(_ => Disconnect());
        OpenFolderCommand = new RelayCommand(_ => OpenFolder());
        OpenBluetoothSettingsCommand = new RelayCommand(_ => OpenBluetoothSettings());
        ClearLogsCommand = new RelayCommand(_ => Logs.Clear());
        RefreshPortsCommand = new RelayCommand(_ => RefreshPorts());
        ApplyCommand = new RelayCommand(_ =>
        {
            ApplySettingsToService();
            Status = "设置已保存并应用到客户端。";
        });
        BrowseOutputCommand = new RelayCommand(_ => BrowseOutputFolder());
        AutoScanCommand = new AsyncRelayCommand(() => AutoScan());

        SyncFromService();
    }

    public override string Title => "设备";

    public string ClientPath
    {
        get => _clientPath;
        set
        {
            if (SetProperty(ref _clientPath, value))
            {
                ClientArtifactInfo = "客户端路径已更改；重新探测版本以刷新 SHA-256。";
            }
        }
    }

    public string Port
    {
        get => _port;
        set => SetProperty(ref _port, value);
    }

    public string OutputFolder
    {
        get => _outputFolder;
        set => SetProperty(ref _outputFolder, value);
    }

    public bool UseFakeTransport
    {
        get => _useFakeTransport;
        set => SetProperty(ref _useFakeTransport, value);
    }

    public bool AllowWriteCommands
    {
        get => _allowWriteCommands;
        set => SetProperty(ref _allowWriteCommands, value);
    }

    public bool AutoConnect
    {
        get => _autoConnect;
        set => SetProperty(ref _autoConnect, value);
    }

    public bool VerboseConnectOutput
    {
        get => _verboseConnectOutput;
        set => SetProperty(ref _verboseConnectOutput, value);
    }

    public int TimeoutSeconds
    {
        get => _timeoutSeconds;
        set => SetProperty(ref _timeoutSeconds, value);
    }

    public string DeviceText
    {
        get => _deviceText;
        set => SetProperty(ref _deviceText, value);
    }

    public string ClientText
    {
        get => _clientText;
        set => SetProperty(ref _clientText, value);
    }

    public string ClientArtifactInfo
    {
        get => _clientArtifactInfo;
        set => SetProperty(ref _clientArtifactInfo, value);
    }

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public ObservableCollection<string> Ports { get; } = [];
    public ObservableCollection<LogLine> Logs { get; } = [];

    public AsyncRelayCommand BrowseClientCommand { get; }
    public AsyncRelayCommand ConnectCommand { get; }
    public AsyncRelayCommand ProbeClientCommand { get; }
    public AsyncRelayCommand ExportDiagnosticsCommand { get; }
    public RelayCommand DisconnectCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public RelayCommand OpenBluetoothSettingsCommand { get; }
    public RelayCommand ClearLogsCommand { get; }
    public RelayCommand RefreshPortsCommand { get; }
    public RelayCommand ApplyCommand { get; }
    public RelayCommand BrowseOutputCommand { get; }
    public AsyncRelayCommand AutoScanCommand { get; }

    public void ApplySettingsToService()
    {
        Service.Settings = Service.Settings with
        {
            ClientPath = ClientPath,
            Port = Port,
            TimeoutSeconds = TimeoutSeconds,
            AllowWriteCommands = AllowWriteCommands,
            OutputFolder = OutputFolder,
            AutoConnect = AutoConnect,
            VerboseConnectOutput = VerboseConnectOutput
        };
        if (UseFakeTransport && Service.Transport is not FakeTransport)
        {
            Service.SetTransport(new FakeTransport());
        }
        else if (!UseFakeTransport && Service.Transport is FakeTransport)
        {
            Service.SetTransport(new CliTransport(() => Service.Settings));
        }
        Service.SaveSettings();
    }

    private void SyncFromService()
    {
        ClientPath = Service.Settings.ClientPath;
        Port = Service.Settings.Port;
        OutputFolder = Service.Settings.OutputFolder;
        TimeoutSeconds = Service.Settings.TimeoutSeconds;
        AllowWriteCommands = Service.Settings.AllowWriteCommands;
        AutoConnect = Service.Settings.AutoConnect;
        VerboseConnectOutput = Service.Settings.VerboseConnectOutput;
        UseFakeTransport = Service.Transport is FakeTransport;
        UpdateDeviceText();
    }

    private void UpdateDeviceText()
    {
        DeviceText = Service.Device?.Summary ?? "未连接";
        ClientText = Service.ClientVersion;
    }

    private void RefreshPorts()
    {
        Ports.Clear();
        foreach (var p in Pm3Service.ListPorts()) Ports.Add(p);
        if (Ports.Count == 0) Ports.Add("COM3");
        if (string.IsNullOrWhiteSpace(Port) || !Ports.Contains(Port))
        {
            Port = Ports.FirstOrDefault() ?? "COM3";
        }
    }

    private Task BrowseClient()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Proxmark3 client|proxmark3.exe|所有文件|*.*",
            InitialDirectory = Path.GetDirectoryName(ClientPath)
        };
        if (dlg.ShowDialog() == true)
        {
            ClientPath = dlg.FileName;
            ApplySettingsToService();
            Status = $"已选择客户端：{dlg.FileName}";
        }
        return Task.CompletedTask;
    }

    private void BrowseOutputFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择 dump 输出目录",
            InitialDirectory = Directory.Exists(OutputFolder) ? OutputFolder : Service.ClientDirectory()
        };
        if (dlg.ShowDialog() != true) return;
        OutputFolder = dlg.FolderName;
        ApplySettingsToService();
        Status = $"输出目录：{OutputFolder}";
    }

    private async Task Connect()
    {
        ApplySettingsToService();
        var result = await Service.ConnectAsync(CancellationToken.None);
        if (result.LooksSuccessful)
        {
            UpdateDeviceText();
            Status = "连接成功。";
        }
        else
        {
            Status = "连接失败：检查 COM 口、驱动，或设备是否处于刷写模式。";
        }
    }

    private async Task ProbeClient()
    {
        ApplySettingsToService();
        Status = "正在探测客户端版本并计算本地 SHA-256…";
        var result = await Service.ProbeClientAsync(CancellationToken.None);

        try
        {
            if (!File.Exists(ClientPath))
            {
                ClientArtifactInfo = "找不到客户端文件；请检查路径。";
                ClientText = "客户端文件不存在";
                Status = ClientArtifactInfo;
                return;
            }

            var file = new FileInfo(ClientPath);
            await using var stream = file.OpenRead();
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream));
            ClientArtifactInfo = $"{file.Name} · {file.Length:N0} 字节 · 修改时间 {file.LastWriteTime:yyyy-MM-dd HH:mm} · SHA-256 {hash}";
            ClientText = Service.ClientVersion;
            var baseline = string.Equals(Service.ClientVersion, "v4.23346", StringComparison.OrdinalIgnoreCase)
                ? "与 v4.23346 测试基线一致"
                : $"当前版本与 v4.23346 测试基线不同（{Service.ClientVersion}）；请核对固件兼容性";
            Status = result.LooksSuccessful
                ? $"客户端探测成功；{baseline}。SHA-256 仅供手动比对，不代表签名验证。"
                : $"客户端版本探测失败；{baseline}。SHA-256 仅供手动比对，不代表签名验证。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            ClientArtifactInfo = $"客户端文件校验失败：{ex.Message}";
            Status = ClientArtifactInfo;
            MessageBox.Show(ClientArtifactInfo, "客户端校验失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task ExportDiagnostics()
    {
        var dialog = new SaveFileDialog
        {
            Filter = "文本报告|*.txt",
            FileName = $"ProxPocket-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            var report = SupportReportBuilder.Build(
                Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown",
                RuntimeInformation.FrameworkDescription,
                Environment.OSVersion.VersionString,
                RuntimeInformation.OSArchitecture.ToString(),
                Service.Settings,
                UseFakeTransport,
                Service.ClientVersion,
                ExtractClientFingerprint(ClientArtifactInfo),
                File.Exists(ClientPath),
                Service.Device,
                Service.Connected);
            await File.WriteAllTextAsync(dialog.FileName, report, new UTF8Encoding(false));
            Status = $"已导出脱敏诊断报告：{Path.GetFileName(dialog.FileName)}";
            MessageBox.Show(
                "报告不包含控制台日志、卡片 UID、dump 或密钥。发送前仍请自行检查文件内容。",
                "诊断报告已导出",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = $"导出诊断报告失败：{ex.Message}";
            MessageBox.Show(Status, "导出失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string ExtractClientFingerprint(string artifactInfo)
    {
        const string marker = "SHA-256 ";
        var index = artifactInfo.LastIndexOf(marker, StringComparison.Ordinal);
        return index < 0 ? "未计算" : artifactInfo[(index + marker.Length)..].Trim();
    }

    private async Task AutoScan()
    {
        ApplySettingsToService();
        var result = await Service.AutoConnectAsync(CancellationToken.None);
        RefreshPorts();
        Port = Service.Settings.Port;
        if (result.LooksSuccessful)
        {
            UpdateDeviceText();
            Status = $"自动扫描连上了 {Service.Settings.Port}。";
        }
        else
        {
            Status = "扫描完所有串口都没连上：换线（很多线只能充电）、装驱动，或在命令行页手动指定端口。";
        }
    }

    private void Disconnect()
    {
        Service.Transport.Close();
        DeviceText = "已断开";
    }

    private void OpenFolder()
    {
        try
        {
            var dir = Service.OutputDirectory();
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "打开目录失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenBluetoothSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Status = $"无法打开 Windows 蓝牙设置：{ex.Message}";
            MessageBox.Show(Status, "打开蓝牙设置失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}

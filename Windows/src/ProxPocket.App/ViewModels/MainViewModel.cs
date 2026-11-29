using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using ProxPocket.Core.Common;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;

namespace ProxPocket.App.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly Pm3Service _service = new();
    private object? _current_page;
    private CancellationTokenSource? _autoScanCts;
    private string _statusText = "未连接";
    private string _deviceText = "设备：未连接";
    private string _clientText = "客户端：未知";

    public MainViewModel()
    {
        Device = new DeviceViewModel(_service);
        HighFrequency = new HighFrequencyViewModel(_service);
        Iso15 = new Iso15ViewModel(_service);
        Felica = new FelicaViewModel(_service);
        Emrtd = new EmrtdViewModel(_service);
        Seos = new SeosViewModel(_service);
        Fmcos = new FmcosViewModel(_service);
        HighFrequencyGroup = new HighFrequencyGroupViewModel(HighFrequency, Iso15, Felica, Emrtd, Seos, Fmcos);
        LowFrequency = new LowFrequencyViewModel(_service);
        Sniff = new SniffViewModel(_service);
        Dictionary = new DictionaryViewModel(_service);
        Macro = new MacroViewModel(_service);
        Firmware = new FirmwareViewModel(_service);
        Terminal = new TerminalViewModel(_service);

        Pages =
        [
            NavItem("设备", Device),
            NavItem("高频卡片", HighFrequencyGroup),
            NavItem("低频卡片", LowFrequency),
            NavItem("嗅探采集", Sniff),
            NavItem("字典管理", Dictionary),
            NavItem("宏命令", Macro),
            NavItem("固件刷写", Firmware),
            NavItem("命令行", Terminal)
        ];
        CurrentPage = Device;

        _service.LogReceived += OnServiceLog;
        _service.StateChanged += OnServiceStateChanged;

        ExitCommand = new RelayCommand(_ => Application.Current.Shutdown());
        ReconnectCommand = new AsyncRelayCommand(() => ReconnectAsync());
        AutoScanCommand = new AsyncRelayCommand(() => AutoScanAsync());
        ClearConsoleCommand = new RelayCommand(_ => Logs.Clear());

        HighFrequency.KeyTableResolved += OnKeyTableResolved;
    }

    /// <summary>窗口打开后跑一次：探测客户端 + 扫描串口连接。</summary>
    public async Task StartupAsync()
    {
        Device.ApplySettingsToService();
        await _service.ProbeClientAsync(CancellationToken.None);

        if (!_service.Settings.AutoConnect)
        {
            var result = await _service.ConnectAsync(CancellationToken.None);
            StatusText = result.LooksSuccessful ? "已连接设备。" : "连接失败，可在设备页改串口。";
            return;
        }

        await AutoScanAsync();
    }

    private async Task AutoScanAsync()
    {
        _autoScanCts?.Cancel();
        var cts = new CancellationTokenSource();
        _autoScanCts = cts;
        try
        {
            StatusText = "正在扫描串口…";
            var auto = await _service.AutoConnectAsync(cts.Token);
            // 被手动连接取消时别覆盖状态栏——手动流程会自己汇报连接结果。
            if (cts.IsCancellationRequested) return;
            StatusText = auto.LooksSuccessful
                ? $"已自动连接 {_service.Settings.Port}。"
                : "没找到 PM3 设备，插上后再点“重新连接”。";
        }
        finally
        {
            if (ReferenceEquals(_autoScanCts, cts)) _autoScanCts = null;
            cts.Dispose();
        }
    }

    private void OnKeyTableResolved(object? sender, KeyTableEventArgs e)
    {
        Application.Current?.Dispatcher.BeginInvoke(() => Dictionary.CollectFromKeyTable(e.Output, e.Uid));
    }

    public Pm3Service Service => _service;
    public DeviceViewModel Device { get; }
    public HighFrequencyGroupViewModel HighFrequencyGroup { get; }
    public HighFrequencyViewModel HighFrequency { get; }
    public Iso15ViewModel Iso15 { get; }
    public FelicaViewModel Felica { get; }
    public EmrtdViewModel Emrtd { get; }
    public SeosViewModel Seos { get; }
    public FmcosViewModel Fmcos { get; }
    public LowFrequencyViewModel LowFrequency { get; }
    public SniffViewModel Sniff { get; }
    public DictionaryViewModel Dictionary { get; }
    public MacroViewModel Macro { get; }
    public FirmwareViewModel Firmware { get; }
    public TerminalViewModel Terminal { get; }

    public ObservableCollection<NavItem> Pages { get; } = [];
    public ObservableCollection<LogLine> Logs { get; } = [];

    public NavItem? SelectedItem
    {
        get => Pages.FirstOrDefault(p => ReferenceEquals(p.Page, CurrentPage));
        set
        {
            if (value is not null)
            {
                CurrentPage = value.Page;
            }
        }
    }

    public object? CurrentPage
    {
        get => _current_page;
        set
        {
            if (SetProperty(ref _current_page, value))
            {
                OnPropertyChanged(nameof(SelectedItem));
                OnPropertyChanged(nameof(CurrentTitle));
            }
        }
    }

    public string CurrentTitle => (CurrentPage as PageViewModelBase)?.Title ?? "ProxPocket";

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public string DeviceText
    {
        get => _deviceText;
        set => SetProperty(ref _deviceText, value);
    }

    /// <summary>左侧常驻连接徽章：绿=已连接（带端口），红=未连接。</summary>
    public bool IsConnected => _service.Connected;

    public string ConnBadgeText => _service.Connected
        ? $"已连接 · {_service.Settings.Port}"
        : "未连接设备";

    public string ClientText
    {
        get => _clientText;
        set => SetProperty(ref _clientText, value);
    }

    public RelayCommand ExitCommand { get; }
    public AsyncRelayCommand ReconnectCommand { get; }
    public AsyncRelayCommand AutoScanCommand { get; }
    public RelayCommand ClearConsoleCommand { get; }

    public void PushStatus(string text) => StatusText = text;

    private async Task ReconnectAsync()
    {
        // 手动连接优先：立刻取消还在后台跑的自动扫描，避免它随后探测别的端口
        // （尤其是同一台设备的蓝牙 SPP 口）把刚建立的会话搅断。
        _autoScanCts?.Cancel();
        Device.ApplySettingsToService();
        var result = await _service.ConnectAsync(CancellationToken.None);
        StatusText = result.LooksSuccessful ? "已连接设备。" : "连接失败，查看控制台输出。";
    }

    private NavItem NavItem(string name, PageViewModelBase page) => new(name, page);

    private void OnServiceLog(object? sender, LogLine line)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (IsProgressLine(line.Text) && Logs.Count > 0 && IsProgressLine(Logs[^1].Text))
            {
                Logs[^1] = Logs[^1] with { Text = Logs[^1].Text + line.Text };
                return;
            }

            Logs.Add(line);
            while (Logs.Count > 4000)
            {
                Logs.RemoveAt(0);
            }
        });
    }

    private static bool IsProgressLine(string text) =>
        text.Length is > 0 and <= 60 &&
        text.All(c => c is '.' or '+' or '-' or '\\' or '|' or '/');

    private void OnServiceStateChanged(object? sender, EventArgs e)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            DeviceText = _service.Connected ? $"设备：{_service.Device?.Summary ?? "已连接"}" : "设备：未连接";
            ClientText = $"客户端：{_service.ClientVersion}";
            OnPropertyChanged(nameof(IsConnected));
            OnPropertyChanged(nameof(ConnBadgeText));
            StatusText = _service.Busy ? "正在执行命令…" : StatusText;
        });
    }

    public void Dispose()
    {
        _service.LogReceived -= OnServiceLog;
        _service.StateChanged -= OnServiceStateChanged;
        _service.Dispose();
    }
}

public sealed record NavItem(string Name, PageViewModelBase Page);

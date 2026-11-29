using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;

namespace ProxPocket.App.ViewModels;

public sealed class SniffViewModel : PageViewModelBase
{
    private string _status = "嗅探：开始后可拔线/断开蓝牙去现场（设备保持通电，trace 保留在 RAM），按设备按钮停止，回来重新连接后读轨迹。";
    private string _traceFilter = "trace-";
    private bool _sniffing;
    private string? _selectedTraceFile;

    public SniffViewModel(Pm3Service service) : base(service)
    {
        StartHf14aCommand = new AsyncRelayCommand(() => StartSniff("hf 14a sniff", "ISO14443-A"));
        StartHfCommand = new AsyncRelayCommand(() => StartSniff("hf sniff", "HF 通用"));
        StartIclassCommand = new AsyncRelayCommand(() => StartSniff("hf iclass sniff", "iCLASS"));
        StartLfCommand = new AsyncRelayCommand(() => StartSniff("lf sniff", "LF"));
        List14aCommand = new AsyncRelayCommand(() => ListAsync("hf 14a list"));
        ListMfCommand = new AsyncRelayCommand(() => ListAsync("hf mf list"));
        List15Command = new AsyncRelayCommand(() => ListAsync("hf 15 list"));
        ListIclassCommand = new AsyncRelayCommand(() => ListAsync("hf iclass list"));
        PlotCommand = new AsyncRelayCommand(() => Plot());
        SaveTraceCommand = new AsyncRelayCommand(() => SaveTrace());
        LoadTraceCommand = new AsyncRelayCommand(() => LoadTrace(), _ => SelectedTraceFile?.EndsWith(".trace", StringComparison.OrdinalIgnoreCase) == true);
        RefreshFilesCommand = new RelayCommand(_ => RefreshFiles());
        OpenFolderCommand = new RelayCommand(_ => OpenFolder());
    }

    public override string Title => "嗅探采集";

    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public string TraceFilter { get => _traceFilter; set => SetProperty(ref _traceFilter, value); }
    public bool Sniffing { get => _sniffing; set => SetProperty(ref _sniffing, value); }

    public string? SelectedTraceFile
    {
        get => _selectedTraceFile;
        set
        {
            if (SetProperty(ref _selectedTraceFile, value))
            {
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public ObservableCollection<string> TraceFiles { get; } = [];
    public ObservableCollection<LogLine> TraceLog { get; } = [];

    public AsyncRelayCommand StartHf14aCommand { get; }
    public AsyncRelayCommand StartHfCommand { get; }
    public AsyncRelayCommand StartIclassCommand { get; }
    public AsyncRelayCommand StartLfCommand { get; }
    public AsyncRelayCommand List14aCommand { get; }
    public AsyncRelayCommand ListMfCommand { get; }
    public AsyncRelayCommand List15Command { get; }
    public AsyncRelayCommand ListIclassCommand { get; }
    public AsyncRelayCommand PlotCommand { get; }
    public AsyncRelayCommand SaveTraceCommand { get; }
    public AsyncRelayCommand LoadTraceCommand { get; }
    public RelayCommand RefreshFilesCommand { get; }
    public RelayCommand OpenFolderCommand { get; }

    private async Task StartSniff(string command, string label)
    {
        Sniffing = true;
        Status = $"{label} 嗅探中…按设备按钮结束；现在可以断开连接去现场，设备保持通电即可。";
        await Service.RunAsync(command, CancellationToken.None, timeoutSeconds: 0, keepStdinOpen: true);
        Sniffing = false;
        Status = $"{label} 嗅探已结束，点右侧「列出轨迹」查看；重要数据请先「保存当前 trace」（RAM 断电即失）。";
        RefreshFiles();
    }

    private async Task ListAsync(string command)
    {
        var result = await Service.RunAsync(command, CancellationToken.None, 60);
        TraceLog.Clear();
        foreach (var line in result.Lines.Where(l => l.Kind != Pm3OutputKind.Command))
        {
            TraceLog.Add(line);
        }
        Status = result.LooksSuccessful ? $"{command} 输出 {TraceLog.Count} 行。" : $"{command} 失败：可能还没有 trace 数据。";
    }

    private async Task Plot()
    {
        var result = await Service.RunAsync("data plot", CancellationToken.None, 60);
        Status = result.LooksSuccessful ? "已请求客户端打开波形窗口。" : "data plot 失败：先抓一段数据再试。";
    }

    private async Task SaveTrace()
    {
        var name = $"trace-{DateTime.Now:yyyyMMdd-HHmmss}";
        var result = await Service.RunAsync($"trace save -f {name}", CancellationToken.None, 60);
        Status = result.LooksSuccessful ? $"已保存 {name}.trace 到客户端目录。" : "保存失败：设备 RAM 里可能没有 trace 数据。";
        RefreshFiles();
    }

    private async Task LoadTrace()
    {
        var file = SelectedTraceFile;
        if (file == null) return;
        var name = Path.GetFileNameWithoutExtension(file);
        var result = await Service.RunAsync($"trace load -f {name}", CancellationToken.None, 60);
        Status = result.LooksSuccessful ? $"已载入 {Path.GetFileName(file)}，点「列出轨迹」查看。" : "载入失败。";
    }

    private void RefreshFiles()
    {
        TraceFiles.Clear();
        var dir = Service.OutputDirectory();
        if (!Directory.Exists(dir)) return;
        var pattern = string.IsNullOrWhiteSpace(TraceFilter) ? "trace-*" : $"*{TraceFilter.Trim()}*";
        foreach (var file in Directory.EnumerateFiles(dir, pattern, SearchOption.AllDirectories)
                     .OrderByDescending(File.GetLastWriteTime).Take(60))
        {
            TraceFiles.Add(file);
        }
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
}

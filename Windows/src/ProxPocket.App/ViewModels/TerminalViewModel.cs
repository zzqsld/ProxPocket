using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;

namespace ProxPocket.App.ViewModels;

public sealed class TerminalViewModel : PageViewModelBase
{
    private CancellationTokenSource? _current;
    private string _command = "hw version";
    private string _status = "命令行：直接发送 v4.23346 客户端命令，输出在下方与控制台同步。";

    public TerminalViewModel(Pm3Service service) : base(service)
    {
        RunCommand = new AsyncRelayCommand(() => Run());
        StopCommand = new RelayCommand(_ => Stop());
        ClearCommand = new RelayCommand(_ => Output.Clear());

        foreach (var quick in QuickCommands)
        {
            Quick.Add(quick);
        }
    }

    public override string Title => "命令行";

    public string Command
    {
        get => _command;
        set
        {
            if (SetProperty(ref _command, value))
            {
                OnPropertyChanged(nameof(CanRun));
            }
        }
    }

    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public bool CanRun => !string.IsNullOrWhiteSpace(Command);

    public ObservableCollection<LogLine> Output { get; } = [];
    public ObservableCollection<string> History { get; } = [];
    public ObservableCollection<string> Quick { get; } = [];

    public IReadOnlyList<string> QuickCommands { get; } =
    [
        "hw version",
        "hw status",
        "hw usb",
        "hf 14a reader",
        "hf 14a reader x",
        "hf 15 reader",
        "lf search",
        "hf mf chk --1k -* --emu",
        "data collect",
        "list pm3"
    ];

    public AsyncRelayCommand RunCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand ClearCommand { get; }

    public void RunFromInput() => RunCommand.Execute(null);

    private async Task Run()
    {
        var text = Command.Trim();
        if (text.Length == 0) return;
        if (text.Contains('\0'))
        {
            Status = "命令包含非法字符。";
            return;
        }

        History.Insert(0, text);
        while (History.Count > 50) History.RemoveAt(History.Count - 1);

        Output.Add(new LogLine($">> {text}", Pm3OutputKind.Command, DateTime.Now));
        _current = new CancellationTokenSource();
        Pm3CommandResult result;
        try
        {
            result = await Service.RunAsync(text, _current.Token);
        }
        finally
        {
            _current.Dispose();
            _current = null;
        }
        foreach (var line in result.Lines.Where(l => l.Kind != Pm3OutputKind.Command))
        {
            Output.Add(line);
        }
        Status = result.LooksSuccessful ? $"完成，退出码 {result.ExitCode}。" : $"未成功，退出码 {result.ExitCode}。";
    }

    private void Stop()
    {
        var cts = _current;
        if (cts is null || cts.IsCancellationRequested) return;
        cts.Cancel();
        Status = "已请求停止，正在结束子进程…";
    }
}

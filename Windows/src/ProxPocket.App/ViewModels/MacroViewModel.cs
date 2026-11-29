using System.IO;
using System.Windows;
using Microsoft.Win32;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;

namespace ProxPocket.App.ViewModels;

public sealed class MacroViewModel : PageViewModelBase
{
    private string _linesText = "# 每行一条 PM3 命令，# 开头的行会被忽略\nhf 14a reader\n";
    private string _delayMsText = "300";
    private string _loopCountText = "1";
    private string _status = "宏命令：按顺序逐行执行，等同把命令粘进客户端。";

    public MacroViewModel(Pm3Service service) : base(service)
    {
        RunCommand = new AsyncRelayCommand(() => Run());
        LoadCommand = new RelayCommand(_ => Load());
        SaveCommand = new RelayCommand(_ => Save());
        ExampleCommand = new RelayCommand(_ => LoadExample());
    }

    public override string Title => "宏命令";

    public string LinesText { get => _linesText; set => SetProperty(ref _linesText, value); }
    public string DelayMsText { get => _delayMsText; set => SetProperty(ref _delayMsText, value); }
    public string LoopCountText { get => _loopCountText; set => SetProperty(ref _loopCountText, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }

    public AsyncRelayCommand RunCommand { get; }
    public RelayCommand LoadCommand { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand ExampleCommand { get; }

    private async Task Run()
    {
        var lines = LinesText.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .ToList();
        if (lines.Count == 0)
        {
            Status = "没有可执行的命令行。";
            return;
        }
        if (!int.TryParse(DelayMsText, out var delayMs)) delayMs = 0;
        if (!int.TryParse(LoopCountText, out var loops)) loops = 1;

        var result = await Service.RunMacroLinesAsync(lines, delayMs, loops, CancellationToken.None);
        Status = $"宏执行结束：{lines.Count} 条命令 × {Math.Max(1, loops)} 轮。";
    }

    private void Load()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "宏文件|*.LST;*.lst;*.txt;*.script|所有文件|*.*",
            InitialDirectory = Service.ClientDirectory()
        };
        if (dlg.ShowDialog() != true) return;
        LinesText = File.ReadAllText(dlg.FileName);
        Status = $"已载入 {Path.GetFileName(dlg.FileName)}。";
    }

    private void Save()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "宏文件|*.LST",
            FileName = $"macro-{DateTime.Now:yyyyMMddHHmm}.LST",
            InitialDirectory = Service.ClientDirectory()
        };
        if (dlg.ShowDialog() != true) return;
        File.WriteAllText(dlg.FileName, LinesText);
        Status = $"已保存 {Path.GetFileName(dlg.FileName)}。";
    }

    private void LoadExample()
    {
        LinesText = string.Join(Environment.NewLine,
        [
            "# 例子：读 14A，然后检查扇区 0 的默认密钥",
            "hf 14a reader",
            "hf mf chk --1k -* --tblk 0 --emu"
        ]);
        Status = "已填入示例宏。";
    }
}

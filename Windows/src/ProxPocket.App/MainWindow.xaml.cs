using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ProxPocket.App.ViewModels;
using ProxPocket.Core.Models;

namespace ProxPocket.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _model = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _model;
        _model.Logs.CollectionChanged += (_, _) => ScrollConsoleToEnd();
        Closed += (_, _) => _model.Dispose();
        Loaded += async (_, _) => await _model.StartupAsync();
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: NavItem item })
        {
            _model.CurrentPage = item.Page;
            if (item.Page is HighFrequencyViewModel hf)
            {
                hf.SyncDictionaries();
            }
        }
    }

    private void ClearConsole_Click(object sender, RoutedEventArgs e) => _model.Logs.Clear();

    private void CopyConsole_Click(object sender, RoutedEventArgs e)
    {
        var text = string.Join(Environment.NewLine, _model.Logs.Select(l => $"{l.TimeText}  {l.Text}"));
        try
        {
            Clipboard.SetText(text);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "复制失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportConsole_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"proxpocket-log-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            Filter = "日志文件 (*.txt)|*.txt|全部文件 (*.*)|*.*",
            Title = "导出控制台日志"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var text = string.Join(Environment.NewLine, _model.Logs.Select(l => $"{l.TimeText}  {l.Text}"));
            File.WriteAllText(dlg.FileName, text);
            _model.StatusText = $"日志已导出：{dlg.FileName}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "导出失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>控制台里选中一条日志后按 Ctrl+C，只复制这一条。</summary>
    private void ConsoleList_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.C ||
            (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == 0 ||
            ConsoleList.SelectedItem is not LogLine line)
        {
            return;
        }
        try
        {
            Clipboard.SetText($"{line.TimeText}  {line.Text}");
            e.Handled = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "复制失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenClientFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = _model.Service.ClientDirectory();
        if (!Directory.Exists(dir))
        {
            MessageBox.Show($"目录不存在：{dir}", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    private async void ReadHwVersion_Click(object sender, RoutedEventArgs e)
    {
        _model.Device.ApplySettingsToService();
        var result = await _model.Service.ConnectAsync(CancellationToken.None);
        _model.StatusText = result.LooksSuccessful ? $"设备信息：{_model.Service.Device?.Summary}" : "读取设备信息失败。";
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            "ProxPocket Windows 客户端（MVP）\n\n" +
            "引擎：调用 Proxmark3 官方客户端 v4.23346 的命令，不内置闭源算法。\n" +
            "目标设备：PM3Max-OpenFW v4.23346（capabilities v11）。\n" +
            "写卡类命令默认需要二次确认，可在设备页整体关闭。\n" +
            "本程序不联网、不收费、不验证授权。",
            "关于 ProxPocket",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void ScrollConsoleToEnd()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (_model.Logs.Count > 0)
            {
                ConsoleList.ScrollIntoView(_model.Logs[_model.Logs.Count - 1]);
            }
        });
    }
}

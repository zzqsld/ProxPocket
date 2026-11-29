using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;

namespace ProxPocket.App.ViewModels;

public sealed class FirmwareViewModel : PageViewModelBase
{
    private static readonly string[] CandidateImages =
    [
        @"D:\ProxPocket\firmware\fullimage_v4.23346_pm3max.elf",
        @"D:\ProxPocket\pm3max-openfw\firmware\fullimage_v4.23346_pm3max.elf"
    ];

    private string _imagePath = "";
    private string _portNumber = "";
    private string _verifyText = "未校验";
    private string _status = "固件刷写：调用客户端 --flash，刷入 PM3Max fullimage 镜像。";

    public FirmwareViewModel(Pm3Service service) : base(service)
    {
        _imagePath = CandidateImages.FirstOrDefault(File.Exists) ?? CandidateImages[0];
        _portNumber = ExtractNumber(Service.Settings.Port);

        BrowseCommand = new RelayCommand(_ => Browse());
        FlashCommand = new AsyncRelayCommand(() => Flash());
        VerifyCommand = new AsyncRelayCommand(() => Verify());
        OpenFolderCommand = new RelayCommand(_ => OpenFolder());
    }

    public override string Title => "固件刷写";

    public string ImagePath { get => _imagePath; set => SetProperty(ref _imagePath, value); }
    public string PortNumber { get => _portNumber; set => SetProperty(ref _portNumber, value); }
    public string VerifyText { get => _verifyText; set => SetProperty(ref _verifyText, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public bool ImageExists => File.Exists(ImagePath);

    public RelayCommand BrowseCommand { get; }
    public AsyncRelayCommand FlashCommand { get; }
    public AsyncRelayCommand VerifyCommand { get; }
    public RelayCommand OpenFolderCommand { get; }

    private void Browse()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "固件镜像|*.elf|所有文件|*.*",
            InitialDirectory = Path.GetDirectoryName(ImagePath)
        };
        if (dlg.ShowDialog() != true) return;
        ImagePath = dlg.FileName;
        OnPropertyChanged(nameof(ImageExists));
    }

    private async Task Flash()
    {
        if (!File.Exists(ImagePath))
        {
            Status = "找不到固件镜像文件。";
            return;
        }
        if (Service.Transport is not ProxPocket.Core.Transport.CliTransport)
        {
            Status = "当前是模拟传输模式，刷写需要切回真实客户端。";
            return;
        }
        if (!int.TryParse(PortNumber.Trim(), out var com))
        {
            Status = "请填写 COM 口号，例如 8。";
            return;
        }

        var guide =
            "刷写前请确认：\n" +
            $"1. 镜像：{Path.GetFileName(ImagePath)}\n" +
            $"2. 端口：COM{com}\n" +
            "3. 若设备已在 v4.23346 或更新：按住侧键再插 USB，直到开始刷写。\n" +
            "4. 若设备还是出厂/v4.20728 固件：直接正常插 USB。\n" +
            "刷写会覆盖设备固件，中途不要拔线。确认继续？";
        if (MessageBox.Show(guide, "刷写固件确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        var args = new List<string>
        {
            $"com{com}",
            "--flash",
            "--image",
            ImagePath,
            "--force",
            "--incognito"
        };
        Status = "正在刷写，进度见控制台…";
        var result = await Service.RunFlashAsync(args, CancellationToken.None);
        Status = LooksFlashed(result) ? "刷写输出显示成功，请拔插 USB（不按键）后用“校验版本”确认。" : "刷写未确认成功，请查看控制台输出。";
    }

    private async Task Verify()
    {
        var portText = PortNumber.Trim();
        if (int.TryParse(portText, out var comNumber))
        {
            portText = $"COM{comNumber}";
        }
        Service.Settings = Service.Settings with { Port = portText };
        Service.SaveSettings();
        var result = await Service.ConnectAsync(CancellationToken.None);
        if (!result.LooksSuccessful || Service.Device is null)
        {
            VerifyText = "校验失败：设备未响应或 caps 不匹配。";
            Status = "校验失败，检查端口与固件版本是否匹配客户端。";
            return;
        }
        var device = Service.Device;
        VerifyText = $"{device.Summary}";
        Status = device.SupportsV423346
            ? $"固件 {device.FirmwareTag ?? "版本未知"}，{device.CapabilitiesText}，与 v4.23346 客户端配套。"
            : $"注意：{device.CapabilitiesText}，请把客户端和固件一起升到 v4.23346 后再刷写。";
    }

    private void OpenFolder()
    {
        var dir = Path.GetDirectoryName(ImagePath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            Status = "镜像目录不存在。";
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "打开目录失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static bool LooksFlashed(Pm3CommandResult result)
    {
        var text = result.RawText;
        return text.Contains("Done!", StringComparison.OrdinalIgnoreCase)
               || text.Contains("successfully", StringComparison.OrdinalIgnoreCase)
               || text.Contains("Verifying OK", StringComparison.OrdinalIgnoreCase)
               || (result.Completed && !text.Contains("Failed", StringComparison.OrdinalIgnoreCase)
                   && !text.Contains("No COM port provided", StringComparison.OrdinalIgnoreCase)
                   && text.Contains("flash", StringComparison.OrdinalIgnoreCase));
    }

    private static string ExtractNumber(string port)
    {
        var digits = new string(port.Where(char.IsDigit).ToArray());
        return digits.Length > 0 ? digits : "8";
    }
}

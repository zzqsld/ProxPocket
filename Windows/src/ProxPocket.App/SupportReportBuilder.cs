using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using ProxPocket.Core.Models;

namespace ProxPocket.App;

internal static class SupportReportBuilder
{
    public static string Build(
        string appVersion,
        string runtime,
        string osVersion,
        string osArchitecture,
        Pm3Settings settings,
        bool simulatedTransport,
        string clientVersion,
        string clientFingerprint,
        bool clientExists,
        DeviceInfo? device,
        bool connected)
    {
        var report = new StringBuilder();
        var clientFileName = string.Equals(Path.GetFileName(settings.ClientPath), "proxmark3.exe", StringComparison.OrdinalIgnoreCase)
            ? "proxmark3.exe"
            : "自定义客户端文件";
        var port = Regex.IsMatch(settings.Port, @"^COM\d+$", RegexOptions.IgnoreCase)
            ? settings.Port.ToUpperInvariant()
            : "未知/自定义";
        var versionMatch = Regex.Match(clientVersion, @"\bv?\d+(?:\.\d+){1,3}(?:[-+][A-Za-z0-9.-]+)?\b");
        var safeVersion = versionMatch.Success ? versionMatch.Value : "未知/格式不识别";
        var safeFingerprint = Regex.IsMatch(clientFingerprint, @"^[A-Fa-f0-9]{64}$")
            ? clientFingerprint.ToUpperInvariant()
            : "未计算";

        report.AppendLine("ProxPocket 脱敏诊断报告");
        report.AppendLine($"生成时间 (UTC): {DateTime.UtcNow:O}");
        report.AppendLine($"应用版本: {appVersion}");
        report.AppendLine($"运行时: {runtime}");
        report.AppendLine($"操作系统: {osVersion} ({osArchitecture})");
        report.AppendLine($"进程架构: {RuntimeInformation.ProcessArchitecture}");
        report.AppendLine($"客户端文件名: {clientFileName}");
        report.AppendLine($"客户端文件存在: {clientExists}");
        report.AppendLine($"客户端版本: {safeVersion}");
        report.AppendLine($"客户端 SHA-256: {safeFingerprint}");
        report.AppendLine($"串口: {port}");
        report.AppendLine($"模拟传输: {simulatedTransport}");
        report.AppendLine($"设备连接状态: {(connected ? "已连接" : "未连接")}");
        report.AppendLine($"命令超时秒数: {settings.TimeoutSeconds}");
        report.AppendLine($"启动时自动连接: {settings.AutoConnect}");
        report.AppendLine($"允许写卡命令: {settings.AllowWriteCommands}");
        report.AppendLine($"设备家族: {(device?.IsPm3MaxFamily == true ? "PM3Max" : "未知/其他")}");
        report.AppendLine($"客户端/固件能力匹配: {device?.CapabilitiesMatched?.ToString() ?? "未知"}");
        report.AppendLine($"模拟器内存: {device?.EmulatorMemoryBytes?.ToString() ?? "未知"}");
        report.AppendLine();
        report.AppendLine("隐私说明: 未包含绝对路径、控制台日志、命令历史、卡片 UID、dump、密钥或证件数据。");
        return report.ToString();
    }
}

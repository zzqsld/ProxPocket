using Microsoft.Win32;

namespace ProxPocket.Core.Transport;

/// <summary>
/// 蓝牙 SPP 串口识别：注册表 HKLM\HARDWARE\DEVICEMAP\SERIALCOMM 里
/// 值为 COMx、名为 \Device\BthModemN 的项就是“蓝牙链接上的标准串行”。
/// 结果缓存 30 秒，避免每条命令都读注册表。
/// 蓝牙口的直接表现：上一个客户端进程退出后 SPP 链路拆除需要约 1 秒，
/// 其间 CreateFile 会失败（客户端报 invalid serial port），需要客户端 -w 重试。
/// </summary>
public static class BluetoothPortDetector
{
    private static readonly object Sync = new();
    private static HashSet<string> _btPorts = new(StringComparer.OrdinalIgnoreCase);
    private static DateTime _loadedAt = DateTime.MinValue;

    public static bool IsBluetoothPort(string? port)
    {
        if (string.IsNullOrWhiteSpace(port)) return false;
        lock (Sync)
        {
            if ((DateTime.Now - _loadedAt).TotalSeconds > 30)
            {
                RefreshLocked();
            }
            return _btPorts.Contains(port.Trim());
        }
    }

    private static void RefreshLocked()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
            if (key != null)
            {
                foreach (var name in key.GetValueNames())
                {
                    if (name.Contains("BthModem", StringComparison.OrdinalIgnoreCase) &&
                        key.GetValue(name) is string com &&
                        !string.IsNullOrWhiteSpace(com))
                    {
                        set.Add(com.Trim());
                    }
                }
            }
        }
        catch
        {
            // 读不了注册表就当作没有蓝牙口，行为退化为不加 -w
        }
        _btPorts = set;
        _loadedAt = DateTime.Now;
    }
}

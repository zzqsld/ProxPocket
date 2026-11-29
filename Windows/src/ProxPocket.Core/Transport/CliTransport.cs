using ProxPocket.Core.Models;

namespace ProxPocket.Core.Transport;

public sealed class CliTransport : IPm3Transport
{
    private readonly ExternalProcessRunner _runner = new();
    private readonly Func<Pm3Settings> _settingsProvider;
    private bool _open;

    public CliTransport(Func<Pm3Settings> settingsProvider)
    {
        _settingsProvider = settingsProvider;
    }

    public bool IsOpen => _open;
    public event EventHandler<LogLine>? LogReceived;

    public async Task<Pm3CommandResult> ConnectProbeAsync(CancellationToken cancellationToken, bool waitForPort = false)
    {
        var settings = _settingsProvider();
        if (string.IsNullOrWhiteSpace(settings.Port))
        {
            return new Pm3CommandResult("connect", -1, false,
            [
                new LogLine("Choose a COM port first.", Pm3OutputKind.Warning, DateTime.Now)
            ]);
        }

        // 扫描默认不传 -w：蓝牙口连不上时让客户端立刻失败，否则每个无效蓝牙口都要白等 20 秒；
        // 蓝牙补扫（手机刚断开、模块还没释放）时传 -w 让客户端每 500ms 重试
        var args = BuildArguments(settings, "hw version", waitForPort: waitForPort);
        var result = await RunArgumentsAsync("hw version", args, cancellationToken, settings.TimeoutSeconds);
        _open = result.LooksSuccessful;
        return result;
    }

    public Task<Pm3CommandResult> RunAsync(string command, CancellationToken cancellationToken, int timeoutSeconds = 120)
    {
        var settings = _settingsProvider();
        if (!File.Exists(settings.ClientPath))
        {
            return Task.FromResult(Error(settings.ClientPath));
        }

        var args = BuildArguments(settings, command, waitForPort: true);
        return RunArgumentsAsync(command, args, cancellationToken, timeoutSeconds, keepStdinOpen: false);
    }

    public Task<Pm3CommandResult> RunArgumentsAsync(
        string commandLabel,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        int timeoutSeconds = 120,
        bool keepStdinOpen = false)
    {
        var settings = _settingsProvider();
        if (!File.Exists(settings.ClientPath))
        {
            return Task.FromResult(Error(settings.ClientPath));
        }

        return _runner.RunAsync(
            commandLabel,
            settings.ClientPath,
            arguments,
            Path.GetDirectoryName(Path.GetFullPath(settings.ClientPath)) ?? Environment.CurrentDirectory,
            cancellationToken,
            timeoutSeconds,
            keepStdinOpen,
            OnLine);
    }

    public void Close()
    {
        _open = false;
    }

    public ValueTask DisposeAsync()
    {
        Close();
        return ValueTask.CompletedTask;
    }

    private static IReadOnlyList<string> BuildArguments(Pm3Settings settings, string command, bool waitForPort)
    {
        var clean = SanitizeCommand(command);
        var args = new List<string>();
        if (settings.Incognito)
        {
            args.Add("--incognito");
        }

        if (!string.IsNullOrWhiteSpace(settings.Port))
        {
            args.Add("-p");
            args.Add(settings.Port.Trim());
            // 蓝牙 SPP 链路拆除后约 1 秒内无法重开，-w 让客户端每 500ms 重试、最多 20 秒
            if (waitForPort && BluetoothPortDetector.IsBluetoothPort(settings.Port))
            {
                args.Add("-w");
            }
        }

        if (settings.FlushStdout)
        {
            args.Add("-f");
        }

        args.Add("-c");
        args.Add(clean);
        return args;
    }

    private void OnLine(LogLine line)
    {
        LogReceived?.Invoke(this, line);
    }

    private static string SanitizeCommand(string command)
    {
        return command
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("\0", string.Empty, StringComparison.Ordinal)
            .Trim();
    }

    private static Pm3CommandResult Error(string path)
    {
        return new Pm3CommandResult("startup", -1, false,
        [
            new LogLine($"Proxmark3 client not found: {path}", Pm3OutputKind.Error, DateTime.Now)
        ]);
    }
}

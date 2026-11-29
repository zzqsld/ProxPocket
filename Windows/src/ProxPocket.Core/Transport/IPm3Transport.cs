using ProxPocket.Core.Models;

namespace ProxPocket.Core.Transport;

public interface IPm3Transport : IAsyncDisposable
{
    bool IsOpen { get; }
    event EventHandler<LogLine>? LogReceived;
    Task<Pm3CommandResult> ConnectProbeAsync(CancellationToken cancellationToken, bool waitForPort = false);
    Task<Pm3CommandResult> RunAsync(string command, CancellationToken cancellationToken, int timeoutSeconds = 120);
    void Close();
}

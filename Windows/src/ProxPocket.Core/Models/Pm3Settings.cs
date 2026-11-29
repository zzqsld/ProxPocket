namespace ProxPocket.Core.Models;

public sealed record Pm3Settings(
    string ClientPath,
    string Port,
    bool Incognito = true,
    bool FlushStdout = true,
    int TimeoutSeconds = 120,
    bool AllowWriteCommands = true,
    bool AutoOpenOutputFolder = false,
    string OutputFolder = "",
    bool AutoConnect = true,
    bool VerboseConnectOutput = false)
{
    public Pm3Settings WithClientPath(string value) => this with { ClientPath = value };
    public Pm3Settings WithPort(string value) => this with { Port = value };
}

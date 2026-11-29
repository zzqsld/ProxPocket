namespace ProxPocket.Core.Models;

public enum Pm3OutputKind
{
    Normal,
    Info,
    Success,
    Warning,
    Error,
    Hint,
    Command,
    File
}

public sealed record LogLine(string Text, Pm3OutputKind Kind, DateTime Timestamp)
{
    public string TimeText => Timestamp.ToString("HH:mm:ss");
}

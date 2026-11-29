namespace ProxPocket.Core.Models;

public sealed record Pm3CommandResult(
    string Command,
    int ExitCode,
    bool Completed,
    IReadOnlyList<LogLine> Lines)
{
    public string RawText { get; } = string.Join(Environment.NewLine, Lines.Select(l => l.Text));

    public bool LooksSuccessful =>
        Completed &&
        !Lines.Any(l => l.Kind == Pm3OutputKind.Error) &&
        !RawText.Contains("Couldn't connect", StringComparison.OrdinalIgnoreCase) &&
        !RawText.Contains("This command is not available", StringComparison.OrdinalIgnoreCase);
}

using System.Text;
using System.Text.RegularExpressions;
using ProxPocket.Core.Models;

namespace ProxPocket.Core.Transport;

public static partial class Pm3OutputParser
{
    private static readonly Regex AnsiPattern = AnsiRegex();

    public static string StripAnsi(string value) => AnsiPattern.Replace(value, string.Empty);

    public static Pm3OutputKind Classify(string rawLine)
    {
        var line = StripAnsi(rawLine).Trim();
        if (line.StartsWith("[-]", StringComparison.Ordinal) || line.Contains("[!] ", StringComparison.Ordinal))
        {
            return line.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
                   line.Contains("timeout", StringComparison.OrdinalIgnoreCase) ||
                   line.Contains("error", StringComparison.OrdinalIgnoreCase)
                ? Pm3OutputKind.Error
                : Pm3OutputKind.Warning;
        }

        if (line.StartsWith("[+]", StringComparison.Ordinal)) return Pm3OutputKind.Success;
        if (line.StartsWith("[=]", StringComparison.Ordinal)) return Pm3OutputKind.Info;
        if (line.StartsWith("[?]", StringComparison.Ordinal) || line.StartsWith("Hint:", StringComparison.OrdinalIgnoreCase)) return Pm3OutputKind.Hint;
        if (line.StartsWith("Saved ", StringComparison.OrdinalIgnoreCase) || line.Contains("saved to", StringComparison.OrdinalIgnoreCase)) return Pm3OutputKind.File;
        if (line.Contains("pm3 -->", StringComparison.OrdinalIgnoreCase)) return Pm3OutputKind.Command;
        return Pm3OutputKind.Normal;
    }

    public static LogLine ToLogLine(string rawLine)
    {
        var text = StripAnsi(rawLine).TrimEnd('\r');
        return new LogLine(text, Classify(text), DateTime.Now);
    }

    public static string Combine(IEnumerable<string> lines)
    {
        var sb = new StringBuilder();
        foreach (var line in lines)
        {
            sb.AppendLine(StripAnsi(line));
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"\x1B\[[0-?]*[ -/]*[@-~]", RegexOptions.CultureInvariant)]
    private static partial Regex AnsiRegex();
}

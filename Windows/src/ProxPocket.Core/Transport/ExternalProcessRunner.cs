using System.Diagnostics;
using System.Text;
using ProxPocket.Core.Models;

namespace ProxPocket.Core.Transport;

public sealed class ExternalProcessRunner
{
    public async Task<Pm3CommandResult> RunAsync(
        string command,
        string executablePath,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        CancellationToken cancellationToken,
        int timeoutSeconds = 120,
        bool keepStdinOpen = false,
        Action<LogLine>? onLine = null)
    {
        var lines = new List<LogLine>();
        var sync = new object();

        var psi = new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };

        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        JobObject? job = null;

        try
        {
            if (!process.Start())
            {
                lines.Add(new LogLine($"Failed to start {Path.GetFileName(executablePath)}", Pm3OutputKind.Error, DateTime.Now));
                return new Pm3CommandResult(command, -1, false, lines);
            }

            try
            {
                job = JobObject.TryCreate();
                job?.Assign(process.Handle);
            }
            catch
            {
                job?.Dispose();
                job = null;
            }

            if (!keepStdinOpen)
            {
                try
                {
                    process.StandardInput.Close();
                }
                catch
                {
                }
            }

            var progress = new StringBuilder();
            var lastProgressFlush = DateTime.Now;

            // 客户端用 \r 刷新进度，.NET 会把每个 \r 当成换行，于是一个点变一行。这里把纯进度字符攒起来再输出。
            void AddProgress(string token)
            {
                progress.Append(token);
                // 一个点要等两三秒才来，攒够一批或隔一会儿就吐一行，否则界面上像卡住了。
                if (progress.Length >= 32 || (DateTime.Now - lastProgressFlush).TotalSeconds >= 5)
                {
                    FlushProgress();
                }
            }

            void FlushProgress()
            {
                if (progress.Length == 0) return;
                lastProgressFlush = DateTime.Now;
                var line = new LogLine(progress.ToString(), Pm3OutputKind.Normal, DateTime.Now);
                progress.Clear();
                lines.Add(line);
                onLine?.Invoke(line);
            }

            void Add(string? raw, Pm3OutputKind forced = Pm3OutputKind.Normal)
            {
                if (raw is null) return;
                lock (sync)
                {
                    var cleaned = Pm3OutputParser.StripAnsi(raw);
                    var trimmed = cleaned.Trim();
                    if (IsProgressToken(trimmed))
                    {
                        AddProgress(trimmed);
                        return;
                    }

                    if (trimmed.Length == 0 && progress.Length > 0)
                    {
                        return;
                    }

                    FlushProgress();
                    var line = Pm3OutputParser.ToLogLine(cleaned);
                    if (forced != Pm3OutputKind.Normal && line.Kind == Pm3OutputKind.Normal)
                    {
                        line = line with { Kind = forced };
                    }
                    lines.Add(line);
                    onLine?.Invoke(line);
                }
            }

            process.OutputDataReceived += (_, e) => Add(e.Data);
            process.ErrorDataReceived += (_, e) => Add(e.Data, Pm3OutputKind.Error);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (timeoutSeconds > 0)
            {
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            }

            try
            {
                await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
                process.WaitForExit();
                lock (sync)
                {
                    FlushProgress();
                }
                return new Pm3CommandResult(command, process.ExitCode, true, lines);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                lock (sync)
                {
                    FlushProgress();
                    Add(cancellationToken.IsCancellationRequested
                        ? "Stopped by user."
                        : $"Timed out after {timeoutSeconds} seconds.", Pm3OutputKind.Warning);
                }
                return new Pm3CommandResult(command, -2, false, lines);
            }
        }
        catch (Exception ex)
        {
            TryKill(process);
            lines.Add(new LogLine(ex.Message, Pm3OutputKind.Error, DateTime.Now));
            return new Pm3CommandResult(command, -99, false, lines);
        }
        finally
        {
            job?.Dispose();
        }
    }

    private static bool IsProgressToken(string trimmedLine)
    {
        // 客户端每个进度点都是独立一行且带日志前缀（"[=] ."、"[ \ ] ."），前缀不去掉就认不出来。
        var body = trimmedLine;
        if (body.StartsWith('['))
        {
            var tagEnd = body.IndexOf("] ", StringComparison.Ordinal);
            if (tagEnd >= 0)
            {
                body = body[(tagEnd + 2)..].Trim();
            }
        }

        if (body.Length is 0 or > 4)
        {
            return false;
        }

        foreach (var c in body)
        {
            if (c is not ('.' or '+' or '-' or '\\' or '|' or '/'))
            {
                return false;
            }
        }
        return true;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
        }
    }
}

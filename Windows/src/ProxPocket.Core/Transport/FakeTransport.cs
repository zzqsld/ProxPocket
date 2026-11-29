using System.Text.Json;
using ProxPocket.Core.Models;

namespace ProxPocket.Core.Transport;

public sealed class FakeTransport : IPm3Transport
{
    private bool _open;

    public bool IsOpen => _open;
    public event EventHandler<LogLine>? LogReceived;

    public Task<Pm3CommandResult> ConnectProbeAsync(CancellationToken cancellationToken, bool waitForPort = false)
    {
        _open = true;
        return Task.FromResult(From("hw version", new[]
        {
            "[=] No preferences file will be loaded",
            "[+] Communicating with PM3 over USB-CDC",
            "[+] Max frame size: 624 bytes",
            "[+] Emulator memory: 8192 bytes",
            " [ Model ]",
            "  Firmware.................. PM3 GENERIC",
            " [ ARM ]",
            "  Bootrom.... github.com/rfidreadermaker/proxmark3-max-suspect 2024-11-27 11:24:34 77a02f3af",
            "  OS......... github.com/zzqsld/PM3Max-OpenFW/main/v4.23346 2026-11-24 22:03:13 8c21bec9f",
            " [ Hardware ]",
            "  --= uC: AT91SAM7S512 Rev B"
        }));
    }

    public Task<Pm3CommandResult> RunAsync(string command, CancellationToken cancellationToken, int timeoutSeconds = 120)
    {
        _open = true;
        var text = command.ToLowerInvariant();
        if (text.Contains("hf search"))
        {
            return Task.FromResult(From(command, new[]
            {
                "[=] Searching for Topaz tag...",
                "[=] Searching for ISO14443-A tag...",
                "[+] Valid ISO 14443-A tag found",
                "[+]  UID: 11 22 33 44",
                "[+] ATQA: 00 04",
                "[+]  SAK: 08 [2]",
                "[+] Possible types:",
                "[+]     MIFARE Classic 1K",
                "[=] Searching for ISO14443-B tag...",
                "[=] Searching for ISO15693 tag...",
                "[=] Searching for iCLASS / PicoPass tag...",
                "[=] Searching for FeliCa tag...",
                "[+] Hint: Try `hf 14a` commands"
            }));
        }

        if (text.Contains("14a reader"))
        {
            return Task.FromResult(From(command, new[]
            {
                " UID: 11 22 33 44",
                "ATQA: 00 04",
                " SAK: 08 [2]",
                "[+] MIFARE Classic 1K / S50 detected"
            }));
        }

        if (text.Contains("mf chk"))
        {
            var json = JsonSerializer.Serialize(new
            {
                Created = "proxmark3",
                FileType = "mfc v2",
                Card = new { UID = "11223344", ATQA = "0004", SAK = "08" },
                blocks = Enumerable.Range(0, 64).ToDictionary(i => i.ToString(), _ => string.Concat(Enumerable.Repeat("00", 16))),
                SectorKeys = Enumerable.Range(0, 16).ToDictionary(i => i.ToString(), _ => new
                {
                    KeyA = "FFFFFFFFFFFF",
                    KeyB = "FFFFFFFFFFFF",
                    AccessConditions = "FF078069",
                    AccessConditionsText = new Dictionary<string, string>
                    {
                        ["UserData"] = "69"
                    }
                })
            });
            return Task.FromResult(From(command, new[]
            {
                "-----+-----+--------------+---+--------------+----",
                " Sec | Blk | key A        |res| key B        |res",
                "-----+-----+--------------+---+--------------+----",
                " 000 | 003 | FFFFFFFFFFFF | 1 | FFFFFFFFFFFF | 1 ",
                " 001 | 007 | FFFFFFFFFFFF | 1 | FFFFFFFFFFFF | 1 ",
                "-----+-----+--------------+---+--------------+----",
                "( 0:Failed / 1:Success )",
                $"[+] saved json {json}"
            }));
        }

        return Task.FromResult(From(command, new[]
        {
            $"[fake] {command}",
            "[+] success"
        }));
    }

    public void Close() => _open = false;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Pm3CommandResult From(string command, string[] lines)
    {
        var logLines = lines.Select(Pm3OutputParser.ToLogLine).ToList();
        foreach (var line in logLines)
        {
            LogReceived?.Invoke(this, line);
        }
        return new Pm3CommandResult(command, 0, true, logLines);
    }
}

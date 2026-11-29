using System.Globalization;
using System.Text.RegularExpressions;
using ProxPocket.Core.Transport;

namespace ProxPocket.Core.Services;

/// <summary>
/// 解析 `hf mf rdbl` / `hf mf rdsc` 打印的数据块行，例如
/// `[+]   3 | FF FF FF FF FF FF FF 07 80 69 FF FF FF FF FF FF | ....bcdefghi.4`。
/// `|` 之前是每字节两位、空格分隔的十六进制；trailer 行按 KeyA(6) + 控制位(4) + KeyB(6) 排列，
/// 拼起来正好 16 字节。认证失败时客户端不打印块行，所以「解析到完整 16 字节」就等于读块成功。
/// </summary>
public static partial class MfcBlockParser
{
    public static Dictionary<int, byte[]> Parse(string output)
    {
        var blocks = new Dictionary<int, byte[]>();
        foreach (var raw in output.Split('\n'))
        {
            var line = Pm3OutputParser.StripAnsi(raw);
            var match = RowRegex().Match(line);
            if (!match.Success) continue;
            if (!int.TryParse(match.Groups["block"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var block)) continue;

            var rest = match.Groups["data"].Value;
            var bar = rest.IndexOf('|');
            var hexPart = bar >= 0 ? rest[..bar] : rest;
            var hex = new string(hexPart.Where(Uri.IsHexDigit).ToArray());
            if (hex.Length != 32) continue;

            blocks[block] = Convert.FromHexString(hex);
        }
        return blocks;
    }

    [GeneratedRegex(@"^\s*(?:\[[+=\-?!]\]\s*)*(?<block>\d{1,3})\s*\|(?<data>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex RowRegex();
}
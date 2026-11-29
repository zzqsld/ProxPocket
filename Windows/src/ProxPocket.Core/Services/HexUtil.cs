using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ProxPocket.Core.Services;

public static class HexUtil
{
    public static string Normalize(string? value, int? byteLength = null)
    {
        if (value is null) return "";
        var hex = new string(value.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        if (hex.Length % 2 == 1)
        {
            hex = "0" + hex;
        }

        if (byteLength is not null)
        {
            var wanted = byteLength.Value * 2;
            if (hex.Length > wanted)
            {
                hex = hex[^wanted..];
            }
            else
            {
                hex = hex.PadLeft(wanted, '0');
            }
        }

        return hex;
    }

    public static bool IsHex(string? value, int byteLength)
    {
        var normalized = Normalize(value);
        return normalized.Length == byteLength * 2;
    }

    public static byte[] ToBytes(string? hex)
    {
        var clean = Normalize(hex);
        if (clean.Length % 2 != 0)
        {
            clean = "0" + clean;
        }

        var bytes = new byte[clean.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = byte.Parse(clean.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }
        return bytes;
    }

    public static string ToHex(ReadOnlySpan<byte> bytes)
    {
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (var b in bytes)
        {
            sb.Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    public static string Pretty(ReadOnlySpan<byte> bytes)
    {
        var sb = new StringBuilder(bytes.Length * 3);
        for (var i = 0; i < bytes.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    public static string SafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (var c in value)
        {
            sb.Append(invalid.Contains(c) ? '_' : c);
        }
        return sb.Length == 0 ? "card" : sb.ToString();
    }
}

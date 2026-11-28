using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MetaQuestTrayTool.Services;

/// <summary>
/// Headset and device identifiers the tray learns at runtime (Meta DeviceCache serial, Oculus Debug Tool headset
/// list, USB ADB serials). Every log, session-trace and support-export line replaces each registered value with a
/// stable token for this run, such as <c>&lt;headset-3fa9c1&gt;</c>, wherever it appears: inside fingerprints, status
/// banners or exception text, not only after a "serial" label (the November 26 log leaked the serial that way).
/// The token is a keyed hash with a per-process random key: the same serial gives the same token within one run, so
/// lines can be correlated, and nothing outside the process can map it back. The Info page still shows the real
/// serial locally; only diagnostic text is rewritten.
/// </summary>
public static class SensitiveIdentifiers
{
    private static readonly object Sync = new();
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);
    private static Dictionary<string, string> _tokens = new(StringComparer.OrdinalIgnoreCase);
    private static Regex? _pattern;

    public static void RegisterHeadsetSerial(string? serial) => Register(serial, "headset");

    public static void RegisterDeviceSerial(string? serial) => Register(serial, "device");

    /// <summary>Token for a value (registering it as a headset serial), or "unknown" for empty input.</summary>
    public static string TokenFor(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial))
        {
            return "unknown";
        }

        Register(serial, "headset");
        return Volatile.Read(ref _tokens).TryGetValue(serial.Trim(), out var token) ? token : "<id>";
    }

    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        var pattern = Volatile.Read(ref _pattern);
        if (pattern is null)
        {
            return text;
        }

        var tokens = Volatile.Read(ref _tokens);
        return pattern.Replace(text, match => tokens.TryGetValue(match.Value, out var token) ? token : match.Value);
    }

    /// <summary>
    /// Serial-shaped values only: 6–64 letters, digits, '-' or '_', with at least one letter and one digit.
    /// Wireless ADB endpoints (address:port) are not serials; exports redact them as addresses.
    /// </summary>
    internal static bool IsCandidate(string? value)
    {
        if (value is null)
        {
            return false;
        }

        value = value.Trim();
        return value.Length is >= 6 and <= 64
               && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
               && value.Any(char.IsAsciiDigit)
               && value.Any(char.IsAsciiLetter);
    }

    internal static void Register(string? value, string kind)
    {
        if (!IsCandidate(value))
        {
            return;
        }

        var trimmed = value!.Trim();
        lock (Sync)
        {
            if (_tokens.ContainsKey(trimmed))
            {
                return;
            }

            var next = new Dictionary<string, string>(_tokens, StringComparer.OrdinalIgnoreCase)
            {
                [trimmed] = $"<{kind}-{Hash(trimmed)}>"
            };
            var alternatives = next.Keys
                .OrderByDescending(key => key.Length)
                .Select(Regex.Escape);
            var pattern = new Regex(
                $"(?<![A-Za-z0-9])(?:{string.Join("|", alternatives)})(?![A-Za-z0-9])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            Volatile.Write(ref _tokens, next);
            Volatile.Write(ref _pattern, pattern);
        }
    }

    private static string Hash(string value)
    {
        var digest = HMACSHA256.HashData(Key, Encoding.UTF8.GetBytes(value.ToUpperInvariant()));
        return Convert.ToHexString(digest, 0, 3).ToLowerInvariant();
    }
}

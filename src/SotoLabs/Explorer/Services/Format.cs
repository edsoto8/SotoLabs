using System.Globalization;

namespace SotoLabs.Explorer.Services;

/// <summary>Display formatting shared by the list, status bar, preview and dialogs.</summary>
public static class Format
{
    /// <summary>
    /// Makes invisible text-direction controls visible (as U+FFFD) so a name like
    /// "invoice\u202Etxt.exe" cannot display as "invoiceexe.txt". Length is preserved, so match
    /// highlight ranges still line up. Display only: copying and opening use the real name.
    /// </summary>
    public static string Visible(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        if (text.AsSpan().IndexOfAny(BidiControls) < 0) return text;
        return string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++) span[i] = BidiControls.Contains(source[i]) ? '\uFFFD' : source[i];
        });
    }

    private static readonly System.Buffers.SearchValues<char> BidiControls =
        System.Buffers.SearchValues.Create("\u061C\u200E\u200F\u202A\u202B\u202C\u202D\u202E\u2066\u2067\u2068\u2069");

    private static readonly string[] Units = ["bytes", "KB", "MB", "GB", "TB"];

    /// <summary>Binary units (1 KB = 1024 bytes), matching the size: search operator.</summary>
    public static string Size(long? bytes)
    {
        if (bytes is not { } b || b < 0) return "";
        if (b < 1024) return b == 1 ? "1 byte" : $"{b:N0} bytes";
        double value = b;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return value >= 100 ? $"{value.ToString("N0", CultureInfo.InvariantCulture)} {Units[unit]}"
            : $"{value.ToString(value >= 10 ? "N1" : "N2", CultureInfo.InvariantCulture)} {Units[unit]}";
    }

    /// <summary>Compact, unambiguous local date-time ("2026-03-14 09:26").</summary>
    public static string Date(long? ms)
    {
        if (ms is not { } m || m <= 0) return "";
        return DateTimeOffset.FromUnixTimeMilliseconds(m).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    public static string DateLong(long? ms)
    {
        if (ms is not { } m || m <= 0) return "Not available";
        return DateTimeOffset.FromUnixTimeMilliseconds(m).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss (zzz)", CultureInfo.InvariantCulture);
    }

    /// <summary>"just now", "5 min ago", "3 h ago", "2 days ago", else the date.</summary>
    public static string Ago(long ms, long nowMs)
    {
        var seconds = (nowMs - ms) / 1000;
        if (seconds < 0) return Date(ms);
        if (seconds < 60) return "just now";
        if (seconds < 3600) return $"{seconds / 60} min ago";
        if (seconds < 86400) return $"{seconds / 3600} h ago";
        if (seconds < 86400 * 2) return "1 day ago";
        if (seconds < 86400 * 14) return $"{seconds / 86400} days ago";
        return Date(ms);
    }

    public static string Count(int n, string singular, string? plural = null) =>
        n == 1 ? $"1 {singular}" : $"{n:N0} {plural ?? singular + "s"}";
}

using System.Globalization;

namespace FFmpegConverter;

/// <summary>Время в виде «90», «1:30» или «0:01:30.5».</summary>
public static class Timecode
{
    /// <returns>false, если текст непонятен. Пустая строка — это «не задано».</returns>
    public static bool TryParse(string? text, out double? seconds)
    {
        seconds = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        var parts = text.Trim().Replace(',', '.').Split(':');
        if (parts.Length > 3) return false;
        double total = 0;
        for (var i = 0; i < parts.Length; i++)
        {
            var style = i == parts.Length - 1 ? NumberStyles.AllowDecimalPoint : NumberStyles.None;
            if (!double.TryParse(parts[i], style, CultureInfo.InvariantCulture, out var n) || i > 0 && n >= 60) return false;
            total = total * 60 + n;
        }
        if (!double.IsFinite(total) || total > 1_000_000) return false;
        seconds = total;
        return true;
    }

    public static string Format(double? seconds) => seconds is double s
        ? TimeSpan.FromSeconds(s).ToString(s >= 3600 ? @"h\:mm\:ss\.FFF" : @"m\:ss\.FFF", CultureInfo.InvariantCulture).TrimEnd('.')
        : "";
}

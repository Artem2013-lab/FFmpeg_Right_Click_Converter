using System.Globalization;

namespace FFmpegConverter;

/// <summary>Время: показывается как ЧЧ:ММ:СС, при вводе понимаются и краткие «90», «1:30».</summary>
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

    /// <summary>Всегда ЧЧ:ММ:СС (доли секунды — только если они есть).</summary>
    public static string Format(double? seconds)
    {
        if (seconds is not double value) return "";
        var time = TimeSpan.FromMilliseconds(Math.Round(value * 1000));
        var text = string.Create(CultureInfo.InvariantCulture,
            $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}");
        return time.Milliseconds == 0 ? text
            : text + "." + time.Milliseconds.ToString("000", CultureInfo.InvariantCulture).TrimEnd('0');
    }
}

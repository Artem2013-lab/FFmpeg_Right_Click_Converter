using System.Globalization;

namespace FFmpegConverter;

/// <summary>Локальный журнал диагностики. Никуда не отправляется; пароли в него не попадают.</summary>
public static class Log
{
    private const long MaximumBytes = 1024 * 1024;
    private static readonly object Gate = new();

    public static string Folder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FFmpegConverter", "logs");

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string message, Exception? error = null) =>
        Write("ERROR", error is null ? message : message + Environment.NewLine + error);

    /// <summary>Команда для журнала: значение ключа -p (пароль 7-Zip) заменяется звёздочками.</summary>
    public static string Command(string file, IEnumerable<string> arguments) =>
        Path.GetFileName(file) + " " + string.Join(' ', arguments.Select(a =>
            a.Length > 2 && a.StartsWith("-p", StringComparison.Ordinal) ? "-p***" : a.Contains(' ') ? $"\"{a}\"" : a));

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var file = Path.Combine(Folder, "log.txt");
                if (File.Exists(file) && new FileInfo(file).Length > MaximumBytes)
                    File.Move(file, Path.Combine(Folder, "log.old.txt"), overwrite: true);
                File.AppendAllText(file, string.Create(CultureInfo.InvariantCulture,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} [{Environment.ProcessId}] {message}{Environment.NewLine}"));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Журнал вспомогательный: невозможность записи не должна ломать конвертацию.
        }
    }
}

using System.IO;
using System.Text.Json;

namespace FFmpegConverter.App;

public sealed class Settings
{
    public string? FfmpegDirectory { get; set; }
    public bool SkipReencodeConfirmation { get; set; }

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FFmpegConverter");
    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static Settings Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new(); // повреждённые настройки заменяются значениями по умолчанию
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        // Запись через временный файл: сбой не оставит обрезанные настройки.
        File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(this));
        File.Move(FilePath + ".tmp", FilePath, overwrite: true);
    }
}

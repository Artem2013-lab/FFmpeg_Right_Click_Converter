using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FFmpegConverter.App;

public sealed class Settings
{
    public string? FfmpegDirectory { get; set; }
    public bool SkipReencodeConfirmation { get; set; }
    /// <summary>"auto" или код языка.</summary>
    public string Language { get; set; } = "auto";
    /// <summary>"system", "light", "dark" или имя пресета оформления.</summary>
    public string Theme { get; set; } = "system";
    /// <summary>null — акцентный цвет Windows (или цвет пресета).</summary>
    public string? Accent { get; set; }
    public bool Transparency { get; set; } = true;
    public bool NotificationSounds { get; set; } = true;
    public bool ClickSounds { get; set; }
    /// <summary>Отключённые пункты меню. Хранятся отключённые, чтобы новые пункты появлялись сами.</summary>
    public List<string> DisabledActions { get; set; } = [];
    public List<ThemePreset> Presets { get; set; } = [];

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FFmpegConverter");
    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static Settings Load()
    {
        Settings? settings = null;
        try
        {
            if (File.Exists(FilePath)) settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath));
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // повреждённые настройки заменяются значениями по умолчанию
        }
        settings ??= new();
        // Файл мог быть отредактирован вручную: пустые и неверные значения заменяются.
        settings.Language ??= "auto";
        settings.Theme ??= "system";
        if (!ThemePreset.IsColor(settings.Accent)) settings.Accent = null;
        settings.DisabledActions ??= [];
        settings.Presets = (settings.Presets ?? []).Where(p => p is not null && p.IsValid()).ToList();
        return settings;
    }

    [JsonIgnore]
    public IEnumerable<ThemePreset> AllPresets => ThemePreset.BuiltIn.Concat(Presets);

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        // Запись через временный файл: сбой не оставит обрезанные настройки.
        File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(this));
        File.Move(FilePath + ".tmp", FilePath, overwrite: true);
    }
}

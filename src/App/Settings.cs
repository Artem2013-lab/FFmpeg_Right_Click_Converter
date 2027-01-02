using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FFmpegConverter.App;

public sealed class Settings
{
    public const int MaximumTransparency = 100;
    public const int DefaultTransparency = 2;
    /// <summary>Номер набора значений по умолчанию: старые файлы получают новые значения один раз.</summary>
    private const int CurrentRevision = 3;
    /// <summary>Сколько настоящей прозрачности даёт 100% на ползунке (прежние 30%).</summary>
    public const double TransparencyScale = 0.30;

    public string? FfmpegDirectory { get; set; }
    public string? LibreOfficePath { get; set; }
    public string? SevenZipPath { get; set; }
    public string? InkscapePath { get; set; }
    public bool SkipReencodeConfirmation { get; set; }
    /// <summary>Спрашивать перед действиями, при которых часть данных может потеряться.</summary>
    public bool ConfirmDataLoss { get; set; } = true;
    /// <summary>"auto" или код языка.</summary>
    public string Language { get; set; } = "auto";
    /// <summary>"system", "light", "dark" или имя пресета оформления.</summary>
    public string Theme { get; set; } = "system";
    /// <summary>null — акцентный цвет Windows (или цвет пресета).</summary>
    public string? Accent { get; set; }
    /// <summary>Не используется с 1.2.0; оставлен, чтобы старый файл настроек сохранялся без потерь.</summary>
    public bool Transparency { get; set; } = true;
    /// <summary>Положение ползунка прозрачности 0…100; настоящая прозрачность равна значению × TransparencyScale.</summary>
    [JsonPropertyName("BackgroundTransparency")]
    public int WindowTransparency { get; set; } = DefaultTransparency;
    /// <summary>Значение из прежней шкалы. Только читается при обновлении настроек.</summary>
    [JsonPropertyName("WindowTransparency"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PreviousTransparency { get; set; }
    /// <summary>Выключенная прозрачность не забывает положение ползунка.</summary>
    public bool TransparencyEnabled { get; set; } = true;
    [JsonIgnore]
    public int EffectiveTransparency => TransparencyEnabled ? WindowTransparency : 0;
    /// <summary>Обводка выбранной вкладки в окне настроек.</summary>
    public bool TabOutline { get; set; }
    public int Revision { get; set; }
    /// <summary>Подписи вида «.md → .html» в меню Проводника.</summary>
    public bool ShortMenuNames { get; set; }
    /// <summary>Папка для временных файлов; null — системная.</summary>
    public string? TempFolder { get; set; }
    public bool NotificationSounds { get; set; } = true;
    public bool ClickSounds { get; set; }
    /// <summary>Отключённые пункты меню. Хранятся отключённые, чтобы новые пункты появлялись сами.</summary>
    public List<string> DisabledActions { get; set; } = [];
    public List<ThemePreset> Presets { get; set; } = [];

    /// <summary>Тесты подставляют временную папку, чтобы не трогать настройки пользователя.</summary>
    [JsonIgnore]
    public static string Folder { get; set; } = Path.Combine(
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
            Log.Error("Не удалось прочитать настройки", e);
            // Повреждённый файл сохраняется рядом, чтобы его можно было восстановить.
            try { File.Copy(FilePath, FilePath + ".bak", overwrite: true); }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
        }
        return (settings ?? new()).Normalize();
    }

    // Файл мог быть отредактирован вручную: пустые и неверные значения заменяются.
    private Settings Normalize()
    {
        Language ??= "auto";
        Theme ??= "system";
        if (!ThemePreset.IsColor(Accent)) Accent = null;
        if (PreviousTransparency is { } old)
        {
            // Прежние 30% были значением по умолчанию и оказались слишком сильными; выбранные вручную
            // значения сохраняют прежний вид, а всё выше 30% становится новыми 100%.
            WindowTransparency = old == 30 ? DefaultTransparency
                : (int)Math.Round(Math.Clamp(old, 0, 100) / TransparencyScale);
            PreviousTransparency = null;
        }
        // Прежние значения по умолчанию (20% до второго набора, 10% во втором) заменяются один раз.
        else if (Revision < 2 && WindowTransparency == 20 || Revision == 2 && WindowTransparency == 10)
            WindowTransparency = DefaultTransparency;
        Revision = CurrentRevision;
        WindowTransparency = Math.Clamp(WindowTransparency, 0, MaximumTransparency);
        DisabledActions ??= [];
        Presets = (Presets ?? []).Where(p => p is not null && p.IsValid()).ToList();
        return this;
    }

    [JsonIgnore]
    public IEnumerable<ThemePreset> AllPresets => ThemePreset.BuiltIn.Concat(Presets);

    public Settings Clone() => JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(this))!.Normalize();

    public void Save()
    {
        Revision = CurrentRevision;
        Directory.CreateDirectory(Folder);
        // Запись через временный файл: сбой не оставит обрезанные настройки.
        File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(this));
        File.Move(FilePath + ".tmp", FilePath, overwrite: true);
    }
}

public enum CloseAnswer { Yes, No, Cancel }

/// <summary>Черновик окна настроек: действующие настройки не меняются, пока не вызван Apply.</summary>
public sealed class SettingsDraft(Settings live)
{
    private Settings _baseline = live.Clone();

    public Settings Draft { get; private set; } = live.Clone();

    public bool IsDirty => Changed().Count > 0;

    private List<System.Reflection.PropertyInfo> Changed() => typeof(Settings).GetProperties()
        .Where(p => p.CanWrite && p.GetMethod?.IsStatic == false
            && JsonSerializer.Serialize(p.GetValue(Draft)) != JsonSerializer.Serialize(p.GetValue(_baseline)))
        .ToList();

    /// <summary>
    /// Переносит только изменённые поля (то, что поменяли в других окнах, сохраняется) и записывает файл.
    /// При ошибке записи действующие настройки и черновик остаются прежними.
    /// </summary>
    public void Apply()
    {
        var changed = Changed();
        var next = live.Clone();
        var source = Draft.Clone();
        foreach (var property in changed) property.SetValue(next, property.GetValue(source));
        next.Save();
        foreach (var property in changed) property.SetValue(live, property.GetValue(next));
        _baseline = live.Clone();
        Draft = live.Clone();
    }

    /// <summary>true — окно можно закрыть. Вопрос задаётся только при несохранённых изменениях.</summary>
    public bool TryClose(Func<CloseAnswer> ask, Func<bool> apply)
    {
        if (!IsDirty) return true;
        return ask() switch
        {
            CloseAnswer.Yes => apply(),
            CloseAnswer.No => true,
            _ => false,
        };
    }
}

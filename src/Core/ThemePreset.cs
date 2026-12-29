using System.Globalization;
using System.Text.Json;

namespace FFmpegConverter;

/// <summary>Локальный пресет оформления: основа, акцент и фон окна.</summary>
public sealed record ThemePreset(string Name, string Base, string? Accent, string? Background)
{
    public static readonly ThemePreset[] BuiltIn =
    [
        new("Графит", "dark", "#7FA7C9", "#17181A"),
        new("Песок", "light", "#8A5A14", "#FAF6EE"),
    ];

    public static bool IsColor(string? value) =>
        value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(char.IsAsciiHexDigit);

    /// <summary>Яркость 0 (чёрный) … 1 (белый).</summary>
    public static double Brightness(string color)
    {
        double Part(int at) => int.Parse(color.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
        return 0.2126 * Part(1) + 0.7152 * Part(3) + 0.0722 * Part(5);
    }

    /// <summary>Фон должен подходить основе, иначе текст стал бы нечитаемым.</summary>
    public bool IsValid() =>
        !string.IsNullOrWhiteSpace(Name) && Name.Length <= 40 && !Name.Any(char.IsControl)
        && Base is "system" or "light" or "dark"
        && (Accent is null || IsColor(Accent))
        && (Background is null || IsColor(Background)
            && (Base == "dark" && Brightness(Background) <= 0.25 || Base == "light" && Brightness(Background) >= 0.75));

    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>Чтение файла, полученного от кого-то: принимаются только проверенные значения.</summary>
    public static ThemePreset Parse(string json)
    {
        ThemePreset? preset = null;
        if (json.Length <= 4096)
        {
            try { preset = JsonSerializer.Deserialize<ThemePreset>(json); }
            catch (JsonException) { }
        }
        return preset is not null && preset.IsValid() ? preset
            : throw new ConversionException(Loc.T("Это не файл пресета оформления."));
    }
}

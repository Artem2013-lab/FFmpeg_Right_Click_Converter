using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace FFmpegConverter;

/// <summary>
/// Локализация. Ключ — русский текст, поэтому русский перевод не требует словаря.
/// Новый язык — это один файл Lang\код.json (ключ "_name" — название языка); код интерфейса не меняется.
/// </summary>
public static class Loc
{
    public const string Source = "ru";
    private const string Prefix = "Lang.";
    private static Dictionary<string, string> _words = [];

    public static string Current { get; private set; } = Source;

    /// <summary>Коды и названия доступных языков.</summary>
    public static IReadOnlyList<(string Code, string Name)> Languages { get; } =
    [
        (Source, "Русский"),
        .. Assembly.GetExecutingAssembly().GetManifestResourceNames()
            .Where(n => n.StartsWith(Prefix) && n.EndsWith(".json"))
            .Select(n => n[Prefix.Length..^5])
            .Order()
            .Select(code => (code, Load(code).GetValueOrDefault("_name", code))),
    ];

    /// <summary>"auto" — по языку Windows; неизвестный язык системы заменяется английским.</summary>
    public static void SetLanguage(string? code, string? systemLanguage = null)
    {
        if (string.IsNullOrEmpty(code) || code == "auto")
            code = systemLanguage ?? CultureInfo.InstalledUICulture.TwoLetterISOLanguageName;
        if (Languages.All(l => l.Code != code)) code = "en";
        Current = code;
        _words = code == Source ? [] : Load(code);
    }

    public static string T(string text, params object?[] args)
    {
        var translated = _words.GetValueOrDefault(text, text);
        return args.Length == 0 ? translated : string.Format(CultureInfo.CurrentCulture, translated, args);
    }

    public static Dictionary<string, string> Load(string code)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"{Prefix}{code}.json");
        return stream is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
    }
}

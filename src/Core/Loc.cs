using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace FFmpegConverter;

/// <summary>
/// Локализация. Ключ — русский текст; все языки, включая русский, лежат в Lang\код.json.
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
        .. Assembly.GetExecutingAssembly().GetManifestResourceNames()
            .Where(n => n.StartsWith(Prefix) && n.EndsWith(".json"))
            .Select(n => n[Prefix.Length..^5])
            .OrderBy(code => code != Source).ThenBy(code => code, StringComparer.Ordinal)
            .Select(code => (code, Load(code).GetValueOrDefault("_name", code))),
    ];

    /// <summary>"auto" — по языку интерфейса Windows; неизвестный язык системы заменяется английским.</summary>
    public static void SetLanguage(string? code, string? systemLanguage = null)
    {
        // CurrentUICulture — язык, на котором пользователь видит Windows (InstalledUICulture — язык установки).
        if (string.IsNullOrEmpty(code) || code == "auto")
            code = systemLanguage ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        if (Languages.All(l => l.Code != code)) code = "en";
        Current = code;
        _words = Load(code);
    }

    /// <summary>Нет перевода — английский, нет и его — исходная строка.</summary>
    public static string T(string text, params object?[] args)
    {
        if (!_words.TryGetValue(text, out var translated))
            translated = Current == Source ? text : English.GetValueOrDefault(text, text);
        return args.Length == 0 ? translated : string.Format(CultureInfo.CurrentCulture, translated, args);
    }

    private static readonly Lazy<Dictionary<string, string>> EnglishWords = new(() => Load("en"));
    private static Dictionary<string, string> English => EnglishWords.Value;

    public static Dictionary<string, string> Load(string code)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"{Prefix}{code}.json");
        return stream is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
    }
}

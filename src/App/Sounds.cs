using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls.Primitives;

namespace FFmpegConverter.App;

/// <summary>Только системные звуки Windows.</summary>
public static class Sounds
{
    private static Settings? _settings;
    private static SoundPlayer? _click;

    public static void Initialize(Settings settings)
    {
        _settings = settings;
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Windows Navigation Start.wav");
        if (File.Exists(file)) _click = new SoundPlayer(file);
        EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler((_, _) =>
        {
            if (_settings?.ClickSounds == true) Play(() => _click?.Play());
        }));
    }

    public static void Finished(bool success)
    {
        if (_settings?.NotificationSounds == true)
            Play(() => (success ? SystemSounds.Asterisk : SystemSounds.Hand).Play());
    }

    private static void Play(Action sound)
    {
        // Отсутствие или повреждение звукового файла не должно мешать работе.
        try { sound(); }
        catch (Exception e) when (e is IOException or InvalidOperationException or TimeoutException) { }
    }
}

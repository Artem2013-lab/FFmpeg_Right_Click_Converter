using System.Windows;
using System.Windows.Media;

namespace FFmpegConverter.App;

/// <summary>Тема, акцентный цвет и фон окон поверх стандартной темы Fluent.</summary>
public static class Appearance
{
    private static readonly string[] AccentBrushes =
    [
        "AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush", "AccentFillColorTertiaryBrush",
        "AccentButtonBackground", "AccentButtonBackgroundPointerOver", "AccentButtonBackgroundPressed",
        "ProgressBarForeground", "ProgressBarIndeterminateForeground",
        "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundFillCheckedPointerOver",
        "CheckBoxCheckBackgroundFillCheckedPressed",
    ];
    private static Brush? _background;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, object> Painted = [];

    /// <summary>Вызывается до создания первого окна: WPF читает этот переключатель только один раз.</summary>
    public static void ApplyTransparency(Settings settings)
    {
        if (!settings.Transparency)
            AppContext.SetSwitch("Switch.System.Windows.Appearance.DisableFluentThemeWindowBackdrop", true);
    }

    public static void Apply(Settings settings)
    {
        var preset = settings.AllPresets.FirstOrDefault(p => p.Name == settings.Theme);
        var theme = preset?.Base ?? settings.Theme;
        var mode = theme switch { "light" => ThemeMode.Light, "dark" => ThemeMode.Dark, _ => ThemeMode.System };
        var application = Application.Current;
        if (application.ThemeMode != mode) application.ThemeMode = mode;

        var accent = settings.Accent ?? preset?.Accent;
        foreach (var key in AccentBrushes) application.Resources.Remove(key);
        application.Resources.Remove("TextOnAccentFillColorPrimaryBrush");
        application.Resources.Remove("AccentButtonForeground");
        if (accent is not null)
        {
            var color = (Color)ColorConverter.ConvertFromString(accent);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            foreach (var key in AccentBrushes) application.Resources[key] = brush;
            // Подпись на акцентной кнопке должна читаться и на светлом, и на тёмном цвете.
            var text = ThemePreset.Brightness(accent) > 0.55 ? Brushes.Black : Brushes.White;
            application.Resources["TextOnAccentFillColorPrimaryBrush"] = text;
            application.Resources["AccentButtonForeground"] = text;
        }

        _background = preset?.Background is { } background
            ? new SolidColorBrush((Color)ColorConverter.ConvertFromString(background)) : null;
        foreach (Window window in application.Windows) Paint(window);
    }

    /// <summary>Фон пресета; без пресета остаётся фон темы.</summary>
    public static void Paint(Window window)
    {
        if (_background is not null)
        {
            window.Background = _background;
            Painted.AddOrUpdate(window, window);
        }
        // Фон темы не трогаем, если сами его не меняли.
        else if (Painted.Remove(window)) window.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
    }
}

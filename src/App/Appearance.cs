using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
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
    private static int _transparency;
    /// <summary>Настройки и диалоги остаются читаемыми при любом значении ползунка: ошибку можно исправить.</summary>
    private const int ReadableTransparency = 50;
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
        _transparency = settings.WindowTransparency;
        foreach (Window window in application.Windows) Paint(window);
    }

    /// <summary>Фон пресета и прозрачность окна; без них остаётся фон темы.</summary>
    public static void Paint(Window window)
    {
        if (_background is not null)
        {
            window.Background = _background;
            Painted.AddOrUpdate(window, window);
        }
        // Полупрозрачное окно поверх Mica читается непредсказуемо, поэтому фон делается сплошным.
        else if (_transparency > 0)
        {
            window.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
            Painted.AddOrUpdate(window, window);
        }
        // Фон темы не трогаем, если сами его не меняли.
        else if (Painted.Remove(window)) window.ClearValue(System.Windows.Controls.Control.BackgroundProperty);

        if (new WindowInteropHelper(window).Handle != IntPtr.Zero) SetAlpha(window);
        else
        {
            window.SourceInitialized -= SourceReady;
            window.SourceInitialized += SourceReady;
        }
    }

    private static void SourceReady(object? sender, EventArgs e) => SetAlpha((Window)sender!);

    // Window.Opacity без отказа от рамки Windows не работает, поэтому прозрачность задаётся средствами Win32.
    private static void SetAlpha(Window window)
    {
        const int extendedStyle = -20;
        const nint layered = 0x80000;
        const uint alphaFlag = 2;
        var handle = new WindowInteropHelper(window).Handle;
        var style = GetWindowLongPtr(handle, extendedStyle);
        var transparency = window is MainWindow or ProgressWindow or InfoWindow or GifWindow
            ? _transparency : Math.Min(_transparency, ReadableTransparency);
        if (transparency == 0)
        {
            if ((style & layered) != 0) SetWindowLongPtr(handle, extendedStyle, style & ~layered);
            return;
        }
        SetWindowLongPtr(handle, extendedStyle, style | layered);
        SetLayeredWindowAttributes(handle, 0, (byte)(255 * (100 - transparency) / 100), alphaFlag);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(IntPtr window, int index, nint value);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);
}

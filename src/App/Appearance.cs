using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace FFmpegConverter.App;

/// <summary>
/// Тема, акцентный цвет и фон окон поверх стандартной темы Fluent.
/// Прозрачность настоящая, по пикселям: окно создаётся без системной рамки (иначе Windows этого не позволяет),
/// а прозрачным делается только слой фона из шаблона GlassWindow. Текст и кнопки остаются непрозрачными.
/// </summary>
public static class Appearance
{
    private const double CaptionHeight = 32;
    /// <summary>Совсем нулевая прозрачность пропускала бы щелчки мыши сквозь окно.</summary>
    private const double MinimumOpacity = 1.0 / 255;

    private static readonly string[] AccentBrushes =
    [
        "AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush", "AccentFillColorTertiaryBrush",
        "AccentButtonBackground", "AccentButtonBackgroundPointerOver", "AccentButtonBackgroundPressed",
        "ProgressBarForeground", "ProgressBarIndeterminateForeground",
        "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundFillCheckedPointerOver",
        "CheckBoxCheckBackgroundFillCheckedPressed",
        "CheckBoxCheckBackgroundStrokeChecked", "CheckBoxCheckBackgroundStrokeCheckedPointerOver",
        "CheckBoxCheckBackgroundStrokeCheckedPressed",
        "SliderThumbBackground", "SliderThumbBackgroundPointerOver",
        "RadioButtonOuterEllipseCheckedFill", "RadioButtonOuterEllipseCheckedStroke",
        "RadioButtonCheckOuterEllipseCheckedFillPointerOver", "RadioButtonCheckOuterEllipseCheckedFillPressed",
        "ToggleButtonBackgroundChecked", "ToggleButtonBackgroundCheckedPointerOver", "ToggleButtonBackgroundCheckedPressed",
        "ComboBoxItemPillFillBrush", "ListViewItemPillFillBrush", "TabViewSelectedItemBorderBrush",
        "AccentTextFillColorPrimaryBrush", "AccentTextFillColorSecondaryBrush", "AccentTextFillColorTertiaryBrush",
        "AccentFillColorSelectedTextBackgroundBrush", "AccentControlElevationBorderBrush",
        "HyperlinkForeground", "HyperlinkForegroundPointerOver",
    ];

    // Подчёркивание поля ввода с фокусом — отдельная градиентная кисть.
    private const string FocusBorder = "TextControlElevationBorderFocusedBrush";

    // В теме Fluent фон кнопок и полей сам полупрозрачный: на прозрачном окне он заменяется сплошным.
    private static readonly (string Key, string Light, string Dark)[] SolidBrushes =
    [
        ("ButtonBackground", "#FBFBFB", "#373737"), ("ButtonBackgroundPointerOver", "#F3F3F3", "#404040"),
        ("ButtonBackgroundPressed", "#ECECEC", "#303030"), ("ButtonBackgroundDisabled", "#F0F0F0", "#2F2F2F"),
        ("ComboBoxBackground", "#FBFBFB", "#373737"), ("ComboBoxBackgroundPointerOver", "#F3F3F3", "#404040"),
        ("ComboBoxBackgroundPressed", "#ECECEC", "#303030"), ("ComboBoxBackgroundDisabled", "#F0F0F0", "#2F2F2F"),
        ("ComboBoxDropDownBackground", "#F9F9F9", "#2C2C2C"),
        ("TextControlBackground", "#FFFFFF", "#333333"), ("TextControlBackgroundPointerOver", "#F9F9F9", "#3A3A3A"),
        ("TextControlBackgroundFocused", "#FFFFFF", "#1F1F1F"), ("TextControlBackgroundDisabled", "#F0F0F0", "#2F2F2F"),
        ("CheckBoxCheckBackgroundFillUnchecked", "#FFFFFF", "#2B2B2B"),
        ("CheckBoxCheckBackgroundFillUncheckedPointerOver", "#F3F3F3", "#383838"),
        ("CheckBoxCheckBackgroundFillUncheckedPressed", "#ECECEC", "#404040"),
    ];

    private static Brush? _background;
    private static int _transparency;
    private static int _solid;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, object> Chromed = [];

    /// <summary>Вызывается до создания первого окна: WPF читает переключатель только один раз.</summary>
    public static void Prepare() =>
        // Подложку окон программа назначает сама: прозрачные окна несовместимы с подложкой от темы.
        AppContext.SetSwitch("Switch.System.Windows.Appearance.DisableFluentThemeWindowBackdrop", true);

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
        application.Resources.Remove(FocusBorder);
        if (accent is not null)
        {
            var brush = Solid(accent);
            foreach (var key in AccentBrushes) application.Resources[key] = brush;
            application.Resources[FocusBorder] = Underline(brush.Color);
            // Подпись на акцентной кнопке должна читаться и на светлом, и на тёмном цвете.
            var text = ThemePreset.Brightness(accent) > 0.55 ? Brushes.Black : Brushes.White;
            application.Resources["TextOnAccentFillColorPrimaryBrush"] = text;
            application.Resources["AccentButtonForeground"] = text;
        }
        // Обводка выбранной вкладки показывается только по желанию. Кисть задаётся всегда: стандартная кисть темы
        // для системного акцентного цвета обводки не даёт.
        application.Resources["TabViewSelectedItemBorderBrush"] = !settings.TabOutline ? Brushes.Transparent
            : accent is not null ? Solid(accent)
            : application.TryFindResource("AccentFillColorDefaultBrush") as Brush ?? SystemColors.AccentColorBrush;

        _background = preset?.Background is { } background ? Solid(background) : null;
        foreach (Window window in application.Windows)
        {
            Paint(window);
        }
        Preview(settings.EffectiveTransparency);
    }

    /// <summary>Меняет прозрачность фона всех окон сразу, без сохранения.</summary>
    public static void Preview(int transparency)
    {
        _transparency = Math.Clamp(transparency, 0, Settings.MaximumTransparency);
        var resources = Application.Current.Resources;
        resources["BackgroundOpacity"] = Math.Max(MinimumOpacity, 1 - _transparency * Settings.TransparencyScale / 100.0);
        // Приглушённые подписи на прозрачном фоне читаются плохо.
        resources["HintOpacity"] = _transparency == 0 ? 0.72 : 1.0;
        ApplySolidBrushes();
    }

    private static Brush Underline(Color accent)
    {
        var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(0, 2) };
        brush.RelativeTransform = new ScaleTransform(1, -1, 0.5, 0.5);
        brush.GradientStops.Add(new GradientStop(accent, 1));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x40, 0x80, 0x80, 0x80), 1));
        brush.Freeze();
        return brush;
    }

    private static void ApplySolidBrushes()
    {
        var application = Application.Current;
        var back = (_background ?? application.TryFindResource("SolidBackgroundFillColorBaseBrush")) as SolidColorBrush;
        var dark = back is not null && back.Color.R * 0.299 + back.Color.G * 0.587 + back.Color.B * 0.114 < 128;
        // Ползунок двигается часто: кисти меняются, только когда это действительно нужно.
        var wanted = _transparency == 0 ? 0 : dark ? 2 : 1;
        if (wanted == _solid) return;
        _solid = wanted;
        foreach (var (key, _, _) in SolidBrushes) application.Resources.Remove(key);
        if (wanted == 0) return;
        foreach (var (key, light, night) in SolidBrushes) application.Resources[key] = Solid(dark ? night : light);
    }

    private static SolidColorBrush Solid(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    /// <summary>Оформляет окно. Первый раз вызывается до показа окна.</summary>
    public static void Paint(Window window)
    {
        AddFrame(window);
        if (_background is not null) window.Background = _background;
        else window.SetResourceReference(Control.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
    }

    private static void AddFrame(Window window)
    {
        // AllowsTransparency можно задать только до создания окна Windows.
        if (Chromed.TryGetValue(window, out _) || new WindowInteropHelper(window).Handle != IntPtr.Zero) return;
        Chromed.Add(window, window);
        window.WindowStyle = WindowStyle.None;
        window.AllowsTransparency = true;
        window.SetResourceReference(Control.TemplateProperty, "GlassWindow");
        window.SetResourceReference(Control.ForegroundProperty, "TextFillColorPrimaryBrush");
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = CaptionHeight,
            ResizeBorderThickness = new Thickness(window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip ? 6 : 0),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });
        Bind(SystemCommands.CloseWindowCommand, () => window.Close());
        Bind(SystemCommands.MinimizeWindowCommand, () => SystemCommands.MinimizeWindow(window));
        Bind(SystemCommands.MaximizeWindowCommand, () =>
        {
            if (window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(window);
            else SystemCommands.MaximizeWindow(window);
        });
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(Hook);
            // У окна без системной рамки размер «по содержимому» иначе считается неверно.
            if (window.SizeToContent != SizeToContent.Manual)
                window.Dispatcher.BeginInvoke(window.InvalidateMeasure);
        };

        void Bind(ICommand command, Action action) =>
            window.CommandBindings.Add(new CommandBinding(command, (_, _) => action()));
    }

    private static IntPtr Hook(IntPtr handle, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        const int minMaxInfo = 0x24, settingChange = 0x1A;
        // Окно без системной рамки при разворачивании закрыло бы панель задач: ограничиваем рабочей областью.
        if (message == minMaxInfo) LimitToWorkArea(handle, l);
        // Сменилась тема Windows: сплошные кисти подбираются заново.
        else if (message == settingChange)
            Application.Current.Dispatcher.BeginInvoke(ApplySolidBrushes, System.Windows.Threading.DispatcherPriority.Background);
        return IntPtr.Zero;
    }

    private static void LimitToWorkArea(IntPtr handle, IntPtr info)
    {
        var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(handle, 2), ref monitor)) return;
        var limits = Marshal.PtrToStructure<MinMaxInfo>(info);
        limits.MaxPosition = new Point32 { X = monitor.Work.Left - monitor.Monitor.Left, Y = monitor.Work.Top - monitor.Monitor.Top };
        limits.MaxSize = new Point32 { X = monitor.Work.Right - monitor.Work.Left, Y = monitor.Work.Bottom - monitor.Work.Top };
        Marshal.StructureToPtr(limits, info, false);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32 { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32 { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo { public Point32 Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect32 Monitor, Work; public int Flags; }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, int flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}

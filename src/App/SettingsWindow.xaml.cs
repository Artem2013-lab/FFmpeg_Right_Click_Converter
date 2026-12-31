using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace FFmpegConverter.App;

public partial class SettingsWindow : Window
{
    private const string Caption = "FFmpeg Converter";
    private readonly ConversionQueue _queue;
    private readonly Settings _settings;
    private bool _loading;

    public SettingsWindow(ConversionQueue queue)
    {
        InitializeComponent();
        _queue = queue;
        _settings = queue.Settings;
        Appearance.Paint(this);
        Load();
        BuildActions();
    }

    private void Load()
    {
        _loading = true;
        MainWindow.Fill(LanguageBox, Loc.Languages.Select(l => new Choice(l.Name, l.Code))
            .Prepend(new Choice(Loc.T("Как в Windows"), "auto")), _settings.Language);
        MainWindow.Fill(ThemeBox, new Choice[]
            {
                new(Loc.T("Как в Windows"), "system"), new(Loc.T("Светлая"), "light"), new(Loc.T("Тёмная"), "dark"),
            }
            .Concat(_settings.AllPresets.Select(p => new Choice(Loc.T(p.Name), p.Name))), _settings.Theme);
        var accents = new Choice[]
        {
            new(Loc.T("Системный (или из темы)"), null), new(Loc.T("Синий"), "#0067C0"), new(Loc.T("Зелёный"), "#0F7B0F"),
            new(Loc.T("Фиолетовый"), "#744DA9"), new(Loc.T("Оранжевый"), "#C75300"), new(Loc.T("Розовый"), "#BF0077"),
        }.ToList();
        if (_settings.Accent is { } own && accents.All(a => !Equals(a.Value, own))) accents.Add(new Choice(own, own));
        MainWindow.Fill(AccentBox, accents, _settings.Accent);
        AccentText.Text = _settings.Accent ?? "";
        NotifyBox.IsChecked = _settings.NotificationSounds;
        ClickBox.IsChecked = _settings.ClickSounds;
        TransparencyBox.IsChecked = _settings.Transparency;
        FfmpegText.Text = _queue.FfmpegStatus;
        ApplyHint.Visibility = Shell.RunsInstalledCopy ? Visibility.Collapsed : Visibility.Visible;
        _loading = false;
    }

    private void Save()
    {
        try { _settings.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(e.Message); }
    }

    private void General_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.NotificationSounds = NotifyBox.IsChecked == true;
        _settings.ClickSounds = ClickBox.IsChecked == true;
        var language = (string)(MainWindow.Value(LanguageBox) ?? "auto");
        var changed = language != _settings.Language;
        _settings.Language = language;
        Save();
        if (!changed) return;
        Loc.SetLanguage(language);
        _queue.RecalculateAll();
        RefreshMenu();
        Dispatcher.BeginInvoke(() => ((App)Application.Current).Reload());
    }

    private void Theme_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _settings.Theme = (string)(MainWindow.Value(ThemeBox) ?? "system");
        ApplyLook();
    }

    private void Accent_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _settings.Accent = (string?)MainWindow.Value(AccentBox);
        ApplyLook();
    }

    private void CustomAccent_Click(object sender, RoutedEventArgs e)
    {
        var color = AccentText.Text.Trim();
        if (color.Length > 0 && !ThemePreset.IsColor(color)) { Error(Loc.T("Цвет нужно записать в виде #RRGGBB.")); return; }
        _settings.Accent = color.Length == 0 ? null : color.ToUpperInvariant();
        ApplyLook();
    }

    private void ApplyLook()
    {
        Save();
        Appearance.Apply(_settings);
        Load();
    }

    private void Transparency_Click(object sender, RoutedEventArgs e)
    {
        _settings.Transparency = TransparencyBox.IsChecked == true;
        Save();
    }

    private ThemePreset Current()
    {
        var selected = _settings.AllPresets.FirstOrDefault(p => p.Name == _settings.Theme);
        return new ThemePreset(PresetName.Text.Trim(), selected?.Base ?? _settings.Theme,
            _settings.Accent ?? selected?.Accent, selected?.Background);
    }

    private void Add(ThemePreset preset)
    {
        if (ThemePreset.BuiltIn.Any(p => p.Name == preset.Name) || preset.Name is "system" or "light" or "dark")
            throw new ConversionException(Loc.T("Это имя занято встроенной темой."));
        _settings.Presets.RemoveAll(p => p.Name == preset.Name);
        _settings.Presets.Add(preset);
        _settings.Theme = preset.Name;
        _settings.Accent = null;
        ApplyLook();
    }

    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        var preset = Current();
        if (!preset.IsValid()) { Error(Loc.T("Введите название пресета.")); return; }
        try { Add(preset); }
        catch (ConversionException error) { Error(error.Message); }
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "JSON|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 4096) throw new ConversionException(Loc.T("Это не файл пресета оформления."));
            Add(ThemePreset.Parse(File.ReadAllText(dialog.FileName)));
        }
        catch (Exception error) when (error is ConversionException or IOException or UnauthorizedAccessException)
        {
            Error(error.Message);
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var preset = _settings.AllPresets.FirstOrDefault(p => p.Name == _settings.Theme) ?? Current();
        if (_settings.Accent is { } accent) preset = preset with { Accent = accent };
        if (!preset.IsValid()) { Error(Loc.T("Введите название пресета.")); return; }
        // Диалог сам спрашивает, если файл уже есть.
        var dialog = new SaveFileDialog { Filter = "JSON|*.json", DefaultExt = ".json", OverwritePrompt = true };
        if (dialog.ShowDialog(this) != true) return;
        try { File.WriteAllText(dialog.FileName, preset.ToJson()); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Error(error.Message); }
    }

    private void DeletePreset_Click(object sender, RoutedEventArgs e)
    {
        if (_settings.Presets.RemoveAll(p => p.Name == _settings.Theme) == 0) return;
        _settings.Theme = "system";
        ApplyLook();
    }

    private void BuildActions()
    {
        foreach (var kind in new[] { MediaKind.Video, MediaKind.Audio, MediaKind.Image })
        {
            ActionsPanel.Children.Add(new TextBlock
            {
                Text = kind switch { MediaKind.Video => Loc.T("Видео"), MediaKind.Audio => Loc.T("Аудио"), _ => Loc.T("Изображения") },
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 8, 0, 4),
            });
            foreach (var operation in Presets.Operations.Where(o => o.Kind == kind))
            {
                var box = new CheckBox
                {
                    Content = Loc.T(operation.Title),
                    IsChecked = !_settings.DisabledActions.Contains(operation.Id),
                };
                box.Click += (_, _) =>
                {
                    _settings.DisabledActions.Remove(operation.Id);
                    if (box.IsChecked != true) _settings.DisabledActions.Add(operation.Id);
                    Save();
                    RefreshMenu();
                };
                ActionsPanel.Children.Add(box);
            }
        }
    }

    /// <summary>Если программа установлена, меню в Проводнике сразу получает новые настройки.</summary>
    private void RefreshMenu()
    {
        if (_queue.FFmpeg is null) return;
        try { Shell.RefreshMenu(_queue.FFmpeg, _settings.DisabledActions); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Error(Loc.T("Не удалось обновить контекстное меню:") + "\n" + e.Message);
        }
    }

    private async void ChooseFfmpeg_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Loc.T("Папка с ffmpeg.exe и ffprobe.exe") };
        if (dialog.ShowDialog(this) != true) return;
        _settings.FfmpegDirectory = dialog.FolderName;
        Save();
        await _queue.FindFfmpegAsync();
        _queue.RecalculateAll();
        FfmpegText.Text = _queue.FfmpegStatus;
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        await _queue.WhenIdle;
        if (_queue.FFmpeg is null) { Error(Loc.T("Сначала установите или укажите FFmpeg.")); return; }
        try
        {
            Shell.Install(_queue.FFmpeg, _settings.DisabledActions);
            MessageBox.Show(this, Loc.T("Программа установлена.\n\nПравый клик по файлу → «Показать дополнительные параметры» (или Shift+F10) → FFmpeg Converter."), Caption);
        }
        catch (Exception error)
        {
            Error(Loc.T("Не удалось установить:") + "\n" + error.Message);
        }
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (_queue.IsRunning) { Error(Loc.T("Дождитесь окончания конвертации или отмените её.")); return; }
        if (MessageBox.Show(this, Loc.T("Удалить программу и пункты контекстного меню? Ваши файлы не затрагиваются."),
                Caption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            Shell.Uninstall();
            Shell.RemoveFilesAfterExit();
            Application.Current.Shutdown();
        }
        catch (Exception error)
        {
            Error(Loc.T("Не удалось удалить:") + "\n" + error.Message);
        }
    }

    private void Error(string message) =>
        MessageBox.Show(this, message, Caption, MessageBoxButton.OK, MessageBoxImage.Error);
}

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace FFmpegConverter.App;

/// <summary>Все изменения копятся в черновике и применяются одной кнопкой.</summary>
public partial class SettingsWindow : Window
{
    private const string Caption = "FFmpeg Converter";
    private readonly ConversionQueue _queue;
    private readonly SettingsDraft _draft;
    private bool _loading = true;

    /// <summary>Язык изменён: окно нужно создать заново.</summary>
    public bool Reopen { get; private set; }
    public int SelectedTab { get => Tabs.SelectedIndex; set => Tabs.SelectedIndex = value; }

    public SettingsWindow(ConversionQueue queue)
    {
        InitializeComponent();
        _queue = queue;
        _draft = new SettingsDraft(queue.Settings);
        TransparencySlider.Maximum = Settings.MaximumTransparency;
        Appearance.Paint(this);
        // Закрытие без «Применить» возвращает прежнюю прозрачность.
        Closed += (_, _) => Appearance.Preview(_queue.Settings.EffectiveTransparency);
        Show_Draft();
        ShowTools();
        ShowTabOutline();
    }

    // Рамка фокуса клавиатуры на вкладках тоже выглядит обводкой.
    private void ShowTabOutline()
    {
        foreach (var tab in Tabs.Items.OfType<TabItem>())
        {
            if (_queue.Settings.TabOutline) tab.ClearValue(FocusVisualStyleProperty);
            else tab.FocusVisualStyle = null;
        }
        if (_queue.Settings.TabOutline) Tabs.ClearValue(FocusVisualStyleProperty);
        else Tabs.FocusVisualStyle = null;
    }

    private Settings Draft => _draft.Draft;

    // ---------- Черновик ----------

    private void Show_Draft()
    {
        _loading = true;
        MainWindow.Fill(LanguageBox, Loc.Languages.Select(l => new Choice(l.Name, l.Code))
            .Prepend(new Choice(Loc.T("Как в Windows"), "auto")), Draft.Language);
        SkipBox.IsChecked = Draft.SkipReencodeConfirmation;
        LossBox.IsChecked = Draft.ConfirmDataLoss;
        TabOutlineBox.IsChecked = Draft.TabOutline;
        ShortNamesBox.IsChecked = Draft.ShortMenuNames;
        MainWindow.Fill(ThemeBox, new Choice[]
            {
                new(Loc.T("Как в Windows"), "system"), new(Loc.T("Светлая"), "light"), new(Loc.T("Тёмная"), "dark"),
            }
            .Concat(Draft.AllPresets.Select(p => new Choice(Loc.T(p.Name), p.Name))), Draft.Theme);
        var accents = new Choice[]
        {
            new(Loc.T("Системный (или из темы)"), null), new(Loc.T("Синий"), "#0067C0"), new(Loc.T("Зелёный"), "#0F7B0F"),
            new(Loc.T("Фиолетовый"), "#744DA9"), new(Loc.T("Оранжевый"), "#C75300"), new(Loc.T("Розовый"), "#BF0077"),
        };
        var known = accents.Any(a => Equals(a.Value, Draft.Accent));
        MainWindow.Fill(AccentBox, known ? accents : accents.Append(new Choice(Draft.Accent!, Draft.Accent)), Draft.Accent);
        AccentText.Text = Draft.Accent ?? "";
        TransparencyBox.IsChecked = Draft.TransparencyEnabled;
        TransparencySlider.Value = Draft.WindowTransparency;
        ShowTransparencyRow();
        TransparencyText.Text = Draft.WindowTransparency + "%";
        TempText.Text = Draft.TempFolder ?? Loc.T("Системная: {0}", Path.GetTempPath());
        NotificationBox.IsChecked = Draft.NotificationSounds;
        ClickBox.IsChecked = Draft.ClickSounds;
        ShowActions();
        _loading = false;
        ShowState();
    }

    private void ShowState()
    {
        ApplyButton.IsEnabled = _draft.IsDirty;
        var custom = Draft.Presets.Any(p => p.Name == Draft.Theme);
        DeleteButton.IsEnabled = custom;
        ExportButton.IsEnabled = Draft.AllPresets.Any(p => p.Name == Draft.Theme);
        UninstallButton.IsEnabled = !_setup && Shell.IsInstalled;
        FfmpegText.Text = _queue.FfmpegStatus;
        if (_draft.IsDirty) StatusText.Text = "";
    }

    private void Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Draft.Language = (string)MainWindow.Value(LanguageBox)!;
        Draft.SkipReencodeConfirmation = SkipBox.IsChecked == true;
        Draft.ConfirmDataLoss = LossBox.IsChecked == true;
        Draft.ShortMenuNames = ShortNamesBox.IsChecked == true;
        Draft.TabOutline = TabOutlineBox.IsChecked == true;
        Draft.Theme = (string)MainWindow.Value(ThemeBox)!;
        Draft.WindowTransparency = (int)TransparencySlider.Value;
        TransparencyText.Text = Draft.WindowTransparency + "%";
        Draft.TransparencyEnabled = TransparencyBox.IsChecked == true;
        ShowTransparencyRow();
        Appearance.Preview(Draft.EffectiveTransparency);
        Draft.NotificationSounds = NotificationBox.IsChecked == true;
        Draft.ClickSounds = ClickBox.IsChecked == true;
        ShowState();
    }

    // Выключенный ползунок остаётся на месте, но бледнеет и не двигается.
    private void ShowTransparencyRow()
    {
        TransparencyRow.IsEnabled = Draft.TransparencyEnabled;
        TransparencyRow.Opacity = Draft.TransparencyEnabled ? 1 : 0.4;
    }

    private void CustomAccent_Click(object sender, RoutedEventArgs e)
    {
        var color = AccentText.Text.Trim();
        if (color.Length > 0 && !ThemePreset.IsColor(color)) { Error(Loc.T("Цвет нужно записать в виде #RRGGBB.")); return; }
        Draft.Accent = color.Length == 0 ? null : color.ToUpperInvariant();
        Show_Draft();
    }

    private void Accent_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        Draft.Accent = (string?)MainWindow.Value(AccentBox);
        AccentText.Text = Draft.Accent ?? "";
        ShowState();
    }

    private void ResetTransparency_Click(object sender, RoutedEventArgs e) => TransparencySlider.Value = Settings.DefaultTransparency;

    private void ChooseTemp_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog(this) != true) return;
        Draft.TempFolder = dialog.FolderName;
        Show_Draft();
    }

    private void ResetTemp_Click(object sender, RoutedEventArgs e)
    {
        Draft.TempFolder = null;
        Show_Draft();
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Log.Folder);
            Process.Start(new ProcessStartInfo(Log.Folder) { UseShellExecute = true });
        }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException)
        {
            Log.Error("Не удалось открыть папку журнала", error);
            Error(error.Message);
        }
    }

    private void ShowActions()
    {
        ActionsPanel.Children.Clear();
        var groups = new (string Title, IEnumerable<(string Id, string Title)> Items)[]
        {
            (Loc.T("Видео"), Presets.Operations.Where(o => o.Kind == MediaKind.Video).Select(o => (o.Id, o.Title))),
            (Loc.T("Звук"), Presets.Operations.Where(o => o.Kind == MediaKind.Audio).Select(o => (o.Id, o.Title))),
            (Loc.T("Изображения"), Presets.Operations.Where(o => o.Kind == MediaKind.Image).Select(o => (o.Id, o.Title))
                .Append((InkscapeHandler.ToPng.Id, "SVG → PNG (Inkscape)"))
                .Append((InkscapeHandler.Trace.Id, InkscapeHandler.Trace.Title))),
            (Loc.T("Документы"), LibreOfficeHandler.AllOperations.Select(o => (o.Id, o.Title))),
            (Loc.T("Архивы"), ArchiveHandler.RepackOperations.Select(o => (o.Id, o.Title))),
            (Loc.T("Общие"), [(FileHandlers.Info.Id, FileHandlers.Info.Title)]),
        };
        foreach (var (title, items) in groups)
        {
            var panel = new StackPanel { Margin = new Thickness(8, 4, 0, 0) };
            foreach (var (id, text) in items)
            {
                var box = new CheckBox { Content = Loc.T(text), IsChecked = !Draft.DisabledActions.Contains(id) };
                box.Click += (_, _) =>
                {
                    Draft.DisabledActions = box.IsChecked == true
                        ? Draft.DisabledActions.Where(a => a != id).ToList()
                        : [.. Draft.DisabledActions, id];
                    ShowState();
                };
                panel.Children.Add(box);
            }
            ActionsPanel.Children.Add(new Expander { Header = title, Content = panel, Margin = new Thickness(0, 8, 0, 0) });
        }
    }

    // ---------- Инструменты ----------

    private string? PathOf(ToolId id) => id switch
    {
        ToolId.FFmpeg => Draft.FfmpegDirectory, ToolId.LibreOffice => Draft.LibreOfficePath,
        ToolId.SevenZip => Draft.SevenZipPath, _ => Draft.InkscapePath,
    };

    private void ShowTools()
    {
        ToolsPanel.Children.Clear();
        foreach (var id in new[] { ToolId.FFmpeg, ToolId.LibreOffice, ToolId.SevenZip })
            ShowTool(id);

        ToolsPanel.Children.Add(Text("SVG", bold: true, margin: 24));
        var svg = _queue.FFmpeg?.Decoders.Contains("librsvg") == true;
        ToolsPanel.Children.Add(Text(svg ? Loc.T("✓ Установленный FFmpeg читает SVG.")
            : Loc.T("✗ Установленный FFmpeg не читает SVG.")));
        ToolsPanel.Children.Add(Text(svg || _queue.Tools.GetValueOrDefault(ToolId.Inkscape)?.Found == true
            ? Loc.T("SVG можно преобразовывать в PNG.")
            : Loc.T("Чтобы преобразовывать SVG, установите Inkscape и нажмите «Проверить снова».")));
        ShowTool(ToolId.Inkscape);
    }

    private static TextBlock Text(string text, bool bold = false, double margin = 4) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, margin, 0, 0),
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
    };

    private void ShowTool(ToolId id)
    {
        var info = ExternalTools.Info(id);
        ToolsPanel.Children.Add(Text(info.Name, bold: true, margin: 16));
        string version, path, capabilities;
        if (id == ToolId.FFmpeg)
        {
            var ffmpeg = _queue.FFmpeg;
            version = ffmpeg?.Version ?? "";
            path = ffmpeg?.FfmpegPath ?? "";
            capabilities = ffmpeg is null ? "" : Loc.T("Видео, аудио, изображения и GIF. Форматов: {0}.",
                Presets.Formats.Count(f => Presets.IsAvailable(f, ffmpeg)));
        }
        else
        {
            var tool = _queue.Tools.GetValueOrDefault(id);
            version = tool?.VersionText ?? "";
            path = tool?.Path ?? "";
            capabilities = tool is null ? "" : ExternalTools.Capabilities(tool);
        }
        ToolsPanel.Children.Add(Text(path.Length > 0 ? Loc.T("Установлен: {0}", version) : Loc.T("Не найден")));
        if (path.Length > 0) ToolsPanel.Children.Add(new TextBox { Text = path, IsReadOnly = true, Margin = new Thickness(0, 4, 0, 0) });
        if (capabilities.Length > 0) ToolsPanel.Children.Add(Text(capabilities));
        if (PathOf(id) is { } chosen && chosen != SavedPath(id))
            ToolsPanel.Children.Add(Text(Loc.T("Новый путь (после применения): {0}", chosen)));

        var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        void Add(string title, Action click)
        {
            var button = new Button { Content = title, Margin = new Thickness(0, 0, 8, 0) };
            button.Click += (_, _) => click();
            buttons.Children.Add(button);
        }
        Add(Loc.T("Указать путь…"), () => Choose(id));
        if (PathOf(id) is not null) Add(Loc.T("Искать автоматически"), () => SetPath(id, null));
        Add(Loc.T("Страница загрузки"), () => OpenPage(info.DownloadPage));
        ToolsPanel.Children.Add(buttons);
    }

    private string? SavedPath(ToolId id) => id switch
    {
        ToolId.FFmpeg => _queue.Settings.FfmpegDirectory, ToolId.LibreOffice => _queue.Settings.LibreOfficePath,
        ToolId.SevenZip => _queue.Settings.SevenZipPath, _ => _queue.Settings.InkscapePath,
    };

    private void Choose(ToolId id)
    {
        if (id == ToolId.FFmpeg)
        {
            var folder = new OpenFolderDialog { Title = Loc.T("Папка с ffmpeg.exe и ffprobe.exe") };
            if (folder.ShowDialog(this) == true) SetPath(id, folder.FolderName);
            return;
        }
        var names = ExternalTools.Info(id).FileNames.Where(n => n.Contains('.')).ToList();
        var dialog = new OpenFileDialog { Filter = ExternalTools.Info(id).Name + "|" + string.Join(';', names) };
        if (dialog.ShowDialog(this) == true) SetPath(id, dialog.FileName);
    }

    private void SetPath(ToolId id, string? path)
    {
        if (id == ToolId.FFmpeg) Draft.FfmpegDirectory = path;
        else if (id == ToolId.LibreOffice) Draft.LibreOfficePath = path;
        else if (id == ToolId.SevenZip) Draft.SevenZipPath = path;
        else Draft.InkscapePath = path;
        ShowTools();
        ShowState();
    }

    // Открывается только официальная страница из кода и только по нажатию пользователя.
    private void OpenPage(string address)
    {
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); }
        catch (Win32Exception e) { Error(e.Message + "\n" + address); }
    }

    private async void Recheck_Click(object sender, RoutedEventArgs e)
    {
        RecheckButton.IsEnabled = false;
        try
        {
            await _queue.FindToolsAsync();
            _queue.RecalculateAll();
            ShowTools();
        }
        finally { RecheckButton.IsEnabled = true; }
    }

    // ---------- Пресеты оформления ----------

    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        var name = PresetName.Text.Trim();
        if (name.Length == 0) { Error(Loc.T("Введите название пресета.")); return; }
        if (ThemePreset.BuiltIn.Any(p => p.Name == name || Loc.T(p.Name) == name) || name is "system" or "light" or "dark")
        {
            Error(Loc.T("Это имя занято встроенной темой."));
            return;
        }
        var current = Draft.AllPresets.FirstOrDefault(p => p.Name == Draft.Theme);
        var preset = new ThemePreset(name, current?.Base ?? Draft.Theme, Draft.Accent ?? current?.Accent, current?.Background);
        AddPreset(preset);
    }

    private void AddPreset(ThemePreset preset)
    {
        if (!preset.IsValid() || ThemePreset.BuiltIn.Any(p => p.Name == preset.Name)) { Error(Loc.T("Это имя занято встроенной темой.")); return; }
        Draft.Presets = [.. Draft.Presets.Where(p => p.Name != preset.Name), preset];
        Draft.Theme = preset.Name;
        Draft.Accent = null;
        Show_Draft();
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "JSON|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 4096) throw new ConversionException(Loc.T("Это не файл пресета оформления."));
            AddPreset(ThemePreset.Parse(File.ReadAllText(dialog.FileName)));
        }
        catch (Exception error) when (error is ConversionException or IOException or UnauthorizedAccessException) { Error(error.Message); }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var preset = Draft.AllPresets.First(p => p.Name == Draft.Theme);
        if (Draft.Accent is { } accent) preset = preset with { Accent = accent };
        var dialog = new SaveFileDialog { Filter = "JSON|*.json", FileName = "preset.json" };
        if (dialog.ShowDialog(this) != true) return;
        try { File.WriteAllText(dialog.FileName, preset.ToJson()); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Error(error.Message); }
    }

    private void DeletePreset_Click(object sender, RoutedEventArgs e)
    {
        Draft.Presets = Draft.Presets.Where(p => p.Name != Draft.Theme).ToList();
        Draft.Theme = "system";
        Show_Draft();
    }

    // ---------- Применение и закрытие ----------

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        var languageBefore = Loc.Current;
        if (!Apply()) return;
        ApplyButton.IsEnabled = false;
        await AfterApplyAsync();
        // Язык меняется только у заново созданных окон.
        if (Loc.Current != languageBefore) { Reopen = true; Close(); }
    }

    /// <summary>Сохраняет черновик. При ошибке черновик остаётся в окне.</summary>
    private bool Apply()
    {
        try { _draft.Apply(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Error(Loc.T("Не удалось сохранить настройки. Изменения остались в окне.") + "\n" + error.Message);
            return false;
        }
        Loc.SetLanguage(_queue.Settings.Language);
        Workspace.Root = _queue.Settings.TempFolder;
        Appearance.Apply(_queue.Settings);
        ShowTabOutline();
        return true;
    }

    private async Task AfterApplyAsync()
    {
        try
        {
            await _queue.FindToolsAsync();
            _queue.RecalculateAll();
            StatusText.Text = Shell.RefreshMenu(_queue.FFmpeg, _queue.Tools, _queue.Settings.DisabledActions,
                    _queue.Settings.ShortMenuNames)
                ? Loc.T("Настройки применены.")
                : Loc.T("Изменения появятся в Проводнике после нажатия «Установить или обновить».");
            ShowTools();
            FfmpegText.Text = _queue.FfmpegStatus;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Error(Loc.T("Не удалось обновить контекстное меню:") + "\n" + error.Message);
        }
    }

    // Крестик, кнопка «Закрыть» и Esc (IsCancel — без своего обработчика, иначе вопрос задавался бы дважды),
    // Alt+F4 и закрытие владельца проходят через этот метод.
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        // Во время установки окно не закрывается, чтобы пользователь увидел результат.
        if (_setup) { e.Cancel = true; return; }
        var applied = false;
        var language = Loc.Current;
        e.Cancel = !_draft.TryClose(() => Dialogs.Unsaved(this), () => applied = Apply());
        if (applied)
        {
            Reopen = false;
            _ = AfterCloseAsync(language);
        }
    }

    private async Task AfterCloseAsync(string languageBefore)
    {
        await AfterApplyAsync();
        if (Loc.Current != languageBefore)
            ((App)Application.Current).Reload(openSettings: false);
    }

    // ---------- Установка ----------

    private void ChooseFfmpeg_Click(object sender, RoutedEventArgs e) => Choose(ToolId.FFmpeg);

    private bool _setup;

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_setup) return;
        var update = Shell.IsInstalled;
        StartSetup(Loc.T("Проверка программ и кодеков…"));
        try
        {
            await _queue.WhenIdle;
            if (_queue.IsRunning) { EndSetup(Loc.T("Дождитесь окончания конвертации или отмените её."), success: false); return; }
            var progress = new Progress<(int Percent, string Text)>(step => { if (_setup) ShowStep(step.Percent, step.Text); });
            var ffmpeg = _queue.FFmpeg;
            var tools = _queue.Tools;
            var disabled = _queue.Settings.DisabledActions.ToList();
            var shortNames = _queue.Settings.ShortMenuNames;
            // Копирование и сотни записей реестра выполняются вне потока интерфейса.
            await Task.Run(() => Shell.Install(ffmpeg, tools, disabled, shortNames, progress));
            ShowStep(92, Loc.T("Создание ярлыка…"));
            Shell.FinishInstall();
            EndSetup((update ? Loc.T("Обновление успешно установлено") : Loc.T("Установка успешно завершена")) + "\n"
                + Loc.T("Правый клик по файлу → «Показать дополнительные параметры» (или Shift+F10) → FFmpeg Converter."), success: true);
        }
        catch (OperationCanceledException)
        {
            EndSetup(Loc.T("Отменено"), success: false);
        }
        catch (Exception error)
        {
            // Любая причина должна быть видна здесь же, а не оставить индикатор крутиться.
            Log.Error("Установка не выполнена", error);
            EndSetup(Loc.T("Не удалось установить:") + "\n" + error.Message, success: false);
        }
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (_setup) return;
        if (_queue.IsRunning) { Error(Loc.T("Дождитесь окончания конвертации или отмените её.")); return; }
        if (MessageBox.Show(this, Loc.T("Удалить программу и пункты контекстного меню? Ваши файлы не затрагиваются."), Caption,
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var settings = MessageBox.Show(this, Loc.T("Удалить также настройки и пресеты оформления программы?"), Caption,
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        var installed = Shell.RunsInstalledCopy;
        StartSetup(Loc.T("Удаление программы…"));
        try
        {
            await UninstallWindow.RunAsync(settings, ShowStep);
            EndSetup(Loc.T("Программа удалена."), success: true);
            if (installed)
            {
                await Task.Delay(1500);
                Application.Current.Shutdown();
            }
        }
        catch (Exception error)
        {
            Log.Error("Удаление не выполнено", error);
            EndSetup(Loc.T("Не удалось удалить:") + "\n" + error.Message, success: false);
        }
    }

    private void StartSetup(string text)
    {
        _setup = true;
        InstallButton.IsEnabled = UninstallButton.IsEnabled = ApplyButton.IsEnabled = Tabs.IsHitTestVisible = false;
        SetupPanel.Visibility = SetupProgress.Visibility = Visibility.Visible;
        SetupText.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        SetupProgress.IsIndeterminate = true;
        SetupText.Text = text;
        SetupPanel.BringIntoView();
    }

    private void ShowStep(int percent, string text)
    {
        SetupProgress.IsIndeterminate = false;
        SetupProgress.Value = percent;
        SetupText.Text = text;
    }

    private void EndSetup(string text, bool success)
    {
        _setup = false;
        // Полоса нужна только во время работы, результат остаётся текстом.
        SetupProgress.IsIndeterminate = false;
        SetupProgress.Visibility = Visibility.Collapsed;
        SetupText.Text = (success ? "✓ " : "✗ ") + text;
        if (!success) SetupText.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        InstallButton.IsEnabled = Tabs.IsHitTestVisible = true;
        ShowState();
    }

    private void Error(string message)
    {
        // Ошибка применения при закрытии может прийти, когда окна уже нет.
        if (IsLoaded) MessageBox.Show(this, message, Caption, MessageBoxButton.OK, MessageBoxImage.Error);
        else MessageBox.Show(message, Caption, MessageBoxButton.OK, MessageBoxImage.Error);
    }
}

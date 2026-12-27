using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace FFmpegConverter.App;

public partial class MainWindow : Window
{
    private sealed record Choice(string Title, object? Value)
    {
        public override string ToString() => Title;
    }

    private const string Caption = "FFmpeg Converter";
    private readonly ConversionQueue _queue;
    private readonly ObservableCollection<Job> _jobs;
    private bool _loading; // идёт заполнение панели из задачи
    private JobState? _shownState;

    public MainWindow(ConversionQueue queue)
    {
        InitializeComponent();
        _queue = queue;
        _jobs = queue.Jobs;
        JobList.ItemsSource = _jobs;
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) _queue.Add(null, files, quick: false);
        };
        _queue.Changed += Refresh;
        Closed += (_, _) => _queue.Changed -= Refresh;
        Refresh();
    }

    private FFmpeg? _ffmpeg => _queue.FFmpeg;

    private void Refresh()
    {
        FfmpegText.Text = _queue.FfmpegStatus;
        FfmpegText.ToolTip = _ffmpeg?.FfmpegPath ?? "Официальная страница: https://ffmpeg.org/download.html";
        SkipConfirm.IsChecked = _queue.Settings.SkipReencodeConfirmation;
        EmptyText.Visibility = _jobs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Side.Visibility = _jobs.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (JobList.SelectedItem is null && _jobs.Count > 0) JobList.SelectedIndex = 0;

        var job = _queue.Current;
        CancelButton.IsEnabled = job is not null;
        Progress.IsIndeterminate = job?.Indeterminate ?? false;
        Progress.Value = job?.Percent ?? 0;
        ProgressText.Text = job is not null ? $"{job.Name} · {job.Stage} · {job.Timing}"
            : _jobs.Count > 0 ? $"Готово: {_jobs.Count(j => j.State == JobState.Done)} из {_jobs.Count}" : "";
        // Панель перерисовывается только при смене состояния, чтобы прогресс не стирал набираемый текст.
        var selected = JobList.SelectedItem as Job;
        if (selected?.State != _shownState) Show(selected);
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        foreach (var job in _jobs.Where(j => j.Editable).ToList())
        {
            _queue.Recalculate(job);
            if (job.Plan is null) continue;
            if (ConversionQueue.MayLackSpace(job, out var warning) && MessageBox.Show(this,
                    $"{job.Name}: {warning} Продолжить?", Caption, MessageBoxButton.YesNo, MessageBoxImage.Warning)
                    != MessageBoxResult.Yes)
                continue;
            _queue.Start(job);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _queue.CancelCurrent();

    private void CancelAll_Click(object sender, RoutedEventArgs e) =>
        _queue.CancelWhere(j => j.State is JobState.Ready or JobState.Running);

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (JobList.SelectedItem is not Job job || job.State == JobState.Running) return;
        _jobs.Remove(job);
        Refresh();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = App.BlocksClose(this, _queue);
        base.OnClosing(e);
    }

    // ---------- Панель настроек ----------

    private void JobList_SelectionChanged(object sender, SelectionChangedEventArgs e) => Show(JobList.SelectedItem as Job);

    private void Show(Job? job)
    {
        _shownState = job?.State;
        Panel.IsEnabled = job is { Editable: true } && _ffmpeg is not null;
        if (job is null || _ffmpeg is null) { InfoText.Text = ""; NotesText.Text = ""; return; }
        _loading = true;
        var media = job.Media;
        var o = job.Options;
        var format = Presets.Get(o.Format);
        InfoText.Text = Describe(media);

        var videoSource = media.Kind == MediaKind.Video;
        Visible(ProfileRow, videoSource);
        Fill(ProfileBox, Presets.Profiles.Select(p => new Choice(
                p.Title + (Presets.IsAvailable(p, _ffmpeg) ? "" : " — нет кодека"), p.Id))
            .Prepend(new Choice("Без профиля (вручную)", null)), o.Profile);
        ProfileText.Text = o.Profile is null ? "" : Presets.GetProfile(o.Profile).Description;
        Fill(FormatBox, Presets.FormatsFor(media, _ffmpeg).Select(f => new Choice(f.Title, f.Id)), o.Format);
        Fill(VideoCodecBox, Codecs(format.VideoEncoders), o.VideoCodec);
        Fill(AudioCodecBox, Codecs(format.AudioEncoders), o.AudioCodec);
        Fill(QualityBox,
        [
            new("Максимальное", Quality.Maximum), new("Высокое", Quality.High), new("Сбалансированное", Quality.Balanced),
            new("Маленький файл", Quality.Small), new("Пользовательские", Quality.Custom),
        ], o.Quality);
        Fill(HeightBox, new[] { 2160, 1440, 1080, 720, 480, 360 }.Select(h => new Choice(h + "p", h))
            .Prepend(new Choice("Как в оригинале", null)), o.Height);
        Fill(FpsBox, new[] { 24, 25, 30, 50, 60 }.Select(f => new Choice(f + " кадр/с", f))
            .Prepend(new Choice("Как в оригинале", null)), o.Fps);
        CrfBox.Text = o.Crf?.ToString() ?? "";
        VideoBitrateBox.Text = o.VideoBitrateK?.ToString() ?? "";
        AudioBitrateBox.Text = o.AudioBitrateK?.ToString() ?? "";
        FolderBox.Text = job.Folder ?? "";
        NameBox.Text = job.CustomName ?? Path.GetFileNameWithoutExtension(job.Output);

        var video = format.Kind == MediaKind.Video;
        // Профиль сам задаёт кодеки и размер; изменить их можно, выбрав «Без профиля».
        var manual = o.Profile is null;
        VideoCodecBox.IsEnabled = AudioCodecBox.IsEnabled = HeightBox.IsEnabled = FpsBox.IsEnabled = manual;
        var custom = o.Quality == Quality.Custom;
        Visible(VideoCodecRow, video);
        Visible(AudioCodecRow, format.Kind != MediaKind.Image && media.Audio.Any());
        Visible(CrfRow, custom && (video || format.Id is "jpg" or "webp"));
        CrfLabel.Text = format.Id switch
        {
            "jpg" => "Значение -q:v (2 — лучше, 31 — хуже)",
            "webp" => "Значение -quality (0–100, больше — лучше)",
            _ => "Значение CRF (меньше — лучше)",
        };
        Visible(VideoBitrateRow, custom && video);
        var hasAudio = format.Kind != MediaKind.Image && media.Audio.Any();
        Visible(AudioBitrateRow, custom && hasAudio);
        Visible(HeightRow, format.Kind != MediaKind.Audio);
        Visible(VideoCard, format.Kind != MediaKind.Audio);
        VideoHeader.Text = format.Kind == MediaKind.Image ? "Изображение" : "Видео";
        Visible(AudioCard, hasAudio);
        Visible(FpsRow, video);
        ShowNotes(job);
        _loading = false;
    }

    private void ShowNotes(Job job)
    {
        var lines = new List<string>();
        if (job.PlanError is not null) lines.Add("⚠ " + job.PlanError);
        if (job.Plan is { } plan)
        {
            lines.Add(plan.Reencodes ? "Будет перекодирование с потерями." : "Без потерь качества.");
            lines.AddRange(plan.Warnings.Select(w => "⚠ " + w));
        }
        NotesText.Text = string.Join("\n", lines);
    }

    // Программные кодеки, которых нет в сборке, тоже видны — с пояснением. Аппаратные показываем только рабочие.
    private IEnumerable<Choice> Codecs(string[] encoders) =>
        encoders.Where(e => _ffmpeg!.Encoders.Contains(e) || !(e.EndsWith("_nvenc") || e.EndsWith("_qsv") || e.EndsWith("_amf")))
            .Select(e => new Choice(CodecTitle(e) + (_ffmpeg!.Encoders.Contains(e) ? "" : " — нет в этой сборке FFmpeg"), e))
            .Prepend(new Choice("Копировать без перекодирования", "copy"))
            .Prepend(new Choice("Автоматически", null));

    private static string CodecTitle(string encoder) => encoder switch
    {
        "libx264" => "H.264 (процессор)", "libx265" => "H.265/HEVC (процессор)",
        "libsvtav1" => "AV1 SVT (процессор)", "libaom-av1" => "AV1 libaom (медленно)",
        "libvpx-vp9" => "VP9", "mpeg4" => "MPEG-4", "libmp3lame" => "MP3", "aac" => "AAC", "libopus" => "Opus",
        "libvorbis" => "Vorbis", "flac" => "FLAC", "alac" => "ALAC", "ac3" => "AC-3",
        "pcm_s16le" => "PCM 16 бит", "pcm_s24le" => "PCM 24 бит",
        _ when encoder.EndsWith("_nvenc") => encoder + " (видеокарта NVIDIA)",
        _ when encoder.EndsWith("_qsv") => encoder + " (графика Intel)",
        _ when encoder.EndsWith("_amf") => encoder + " (видеокарта AMD)",
        _ => encoder,
    };

    private static string Describe(MediaInfo media)
    {
        var lines = new List<string> { Path.GetFileName(media.Path), "Формат: " + media.Container };
        foreach (var v in media.Video)
            lines.Add($"Видео: {v.Codec}, {v.Width}×{v.Height}" + (media.Kind == MediaKind.Video && v.Fps > 0 ? $", {v.Fps:0.##} кадр/с" : ""));
        foreach (var a in media.Audio) lines.Add($"Звук: {a.Codec}, {a.SampleRate} Гц, каналов: {a.Channels}");
        if (media.Kind != MediaKind.Image && media.Duration > 0) lines.Add("Длительность: " + ConversionQueue.Time(TimeSpan.FromSeconds(media.Duration)));
        lines.Add($"Размер: {media.Size / 1048576.0:0.0} МБ");
        return string.Join("\n", lines);
    }

    private void Option_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || JobList.SelectedItem is not Job { Editable: true } job || _ffmpeg is null) return;

        var format = (string)Value(FormatBox)!;
        var formatChanged = format != job.Options.Format;
        var quality = (Quality)Value(QualityBox)!;
        var custom = quality == Quality.Custom;
        job.Options = new ConversionOptions(format)
        {
            // Кодек прежнего контейнера может не подойти новому — при смене формата возвращаемся к «авто».
            VideoCodec = formatChanged ? null : (string?)Value(VideoCodecBox),
            AudioCodec = formatChanged ? null : (string?)Value(AudioCodecBox),
            Quality = quality,
            Crf = custom ? Number(CrfBox) : null,
            VideoBitrateK = custom ? Number(VideoBitrateBox) : null,
            AudioBitrateK = custom ? Number(AudioBitrateBox) : null,
            Height = (int?)Value(HeightBox),
            Fps = (int?)Value(FpsBox),
            Profile = formatChanged ? null : job.Options.Profile,
        };
        job.Folder = string.IsNullOrWhiteSpace(FolderBox.Text) ? null : FolderBox.Text.Trim();
        var typed = NameBox.Text.Trim();
        // Имя считается заданным вручную, только если отличается от предложенного.
        if (typed != Path.GetFileNameWithoutExtension(job.Output)) job.CustomName = typed.Length == 0 ? null : typed;
        job.State = JobState.Waiting;
        _queue.Recalculate(job);
        // Значение нельзя читать из полей после Show, поэтому панель перерисовывается в конце.
        Dispatcher.BeginInvoke(() => { if (JobList.SelectedItem == job) Show(job); });
    }

    private void Profile_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || JobList.SelectedItem is not Job { Editable: true } job || _ffmpeg is null) return;
        job.Options = Value(ProfileBox) is string id
            ? Presets.OptionsFor(Presets.GetProfile(id))
            : job.Options with { Profile = null };
        job.State = JobState.Waiting;
        _queue.Recalculate(job);
        Dispatcher.BeginInvoke(() => { if (JobList.SelectedItem == job) Show(job); });
    }

    private void ApplyAll_Click(object sender, RoutedEventArgs e)
    {
        if (JobList.SelectedItem is not Job source) return;
        foreach (var job in _jobs.Where(j => j != source && j.Editable && j.Media.Kind == source.Media.Kind))
        {
            job.Options = source.Options;
            job.Folder = source.Folder;
            job.State = JobState.Waiting;
            _queue.Recalculate(job);
        }
    }

    private static void Fill(ComboBox box, IEnumerable<Choice> choices, object? selected)
    {
        var list = choices.ToList();
        box.ItemsSource = list;
        box.SelectedItem = list.FirstOrDefault(c => Equals(c.Value, selected)) ?? list.FirstOrDefault();
    }

    private static object? Value(ComboBox box) => (box.SelectedItem as Choice)?.Value;

    private static int? Number(TextBox box) =>
        string.IsNullOrWhiteSpace(box.Text) ? null
        : int.TryParse(box.Text.Trim(), out var n) ? n : -1; // -1 отклоняется проверкой диапазона

    private static void Visible(UIElement element, bool visible) =>
        element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    private void Error(string message) =>
        MessageBox.Show(this, message, Caption, MessageBoxButton.OK, MessageBoxImage.Error);

    // ---------- Кнопки ----------

    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        MenuButton.ContextMenu.PlacementTarget = MenuButton;
        MenuButton.ContextMenu.IsOpen = true;
    }

    private void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        var all = MediaInfo.VideoExtensions.Concat(MediaInfo.AudioExtensions).Concat(MediaInfo.ImageExtensions);
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            Filter = "Медиафайлы|" + string.Join(';', all.Select(x => "*." + x)) + "|Все файлы|*.*",
        };
        if (dialog.ShowDialog(this) == true) _queue.Add(null, dialog.FileNames, quick: false);
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog(this) != true) return;
        FolderBox.Text = dialog.FolderName;
        Option_Changed(sender, e);
    }

    private async void ChooseFfmpeg_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Папка с ffmpeg.exe и ffprobe.exe" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _queue.Settings.FfmpegDirectory = dialog.FolderName;
            _queue.Settings.Save();
            await _queue.FindFfmpegAsync();
            Show(JobList.SelectedItem as Job);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Error(error.Message);
        }
    }

    private void SkipConfirm_Click(object sender, RoutedEventArgs e)
    {
        _queue.Settings.SkipReencodeConfirmation = SkipConfirm.IsChecked == true;
        try { _queue.Settings.Save(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Error(error.Message); }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        await _queue.WhenIdle;
        if (_ffmpeg is null) { Error("Сначала установите или укажите FFmpeg."); return; }
        try
        {
            Shell.Install(_ffmpeg);
            MessageBox.Show(this,
                "Меню установлено.\n\nПравый клик по файлу → «Показать дополнительные параметры» (или Shift+F10) → FFmpeg Converter.",
                Caption);
        }
        catch (Exception error)
        {
            Error("Не удалось установить меню:\n" + error.Message);
        }
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (_queue.IsRunning) { Error("Дождитесь окончания конвертации или отмените её."); return; }
        if (MessageBox.Show(this, "Удалить программу и пункты контекстного меню? Ваши файлы не затрагиваются.",
                Caption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            Shell.Uninstall();
            Shell.RemoveFilesAfterExit();
            Application.Current.Shutdown();
        }
        catch (Exception error)
        {
            Error("Не удалось удалить:\n" + error.Message);
        }
    }
}

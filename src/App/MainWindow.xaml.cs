using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace FFmpegConverter.App;

/// <summary>Строка выпадающего списка.</summary>
public sealed record Choice(string Title, object? Value)
{
    public override string ToString() => Title;
}

public partial class MainWindow : Window
{
    private const string Caption = "FFmpeg Converter";
    private readonly ConversionQueue _queue;
    private readonly ObservableCollection<Job> _jobs;
    private bool _loading; // идёт заполнение панели из задачи
    private JobState? _shownState;
    private SettingsWindow? _settingsWindow;
    private CancellationTokenSource? _preview;
    private readonly DispatcherTimer _animation = new();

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
        Closed += (_, _) =>
        {
            _queue.Changed -= Refresh;
            StopPreview();
        };
        Appearance.Paint(this);
        Refresh();
    }

    private FFmpeg? _ffmpeg => _queue.FFmpeg;

    private void Refresh()
    {
        FfmpegText.Text = _queue.FfmpegStatus;
        FfmpegText.ToolTip = _ffmpeg?.FfmpegPath ?? Loc.T("Официальная страница: https://ffmpeg.org/download.html");
        SkipConfirm.IsChecked = _queue.Settings.SkipReencodeConfirmation;
        EmptyText.Visibility = _jobs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Side.Visibility = _jobs.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (JobList.SelectedItem is null && _jobs.Count > 0) JobList.SelectedIndex = 0;

        var job = _queue.Current;
        CancelButton.IsEnabled = job is not null;
        Progress.IsIndeterminate = job?.Indeterminate ?? false;
        Progress.Value = job?.Percent ?? 0;
        ProgressText.Text = job is not null ? $"{job.Name} · {job.Stage} · {job.Timing}"
            : _jobs.Count > 0 ? Loc.T("Готово: {0} из {1}", _jobs.Count(j => j.State == JobState.Done), _jobs.Count) : "";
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
                    Loc.T("{0}: {1} Продолжить?", job.Name, warning), Caption, MessageBoxButton.YesNo, MessageBoxImage.Warning)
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
        StopPreview();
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
                Loc.T(p.Title) + (Presets.IsAvailable(p, _ffmpeg) ? "" : " — " + Loc.T("нет кодека")), p.Id))
            .Prepend(new Choice(Loc.T("Без профиля (вручную)"), null)), o.Profile);
        ProfileText.Text = o.Profile is null ? "" : Loc.T(Presets.GetProfile(o.Profile).Description);
        Fill(FormatBox, Presets.FormatsFor(media, _ffmpeg).Select(f => new Choice(Loc.T(f.Title), f.Id)), o.Format);
        Fill(VideoCodecBox, Codecs(format.VideoEncoders), o.VideoCodec);
        Fill(AudioCodecBox, Codecs(format.AudioEncoders), o.AudioCodec);
        Fill(QualityBox,
        [
            new(Loc.T("Максимальное"), Quality.Maximum), new(Loc.T("Высокое"), Quality.High), new(Loc.T("Сбалансированное"), Quality.Balanced),
            new(Loc.T("Маленький файл"), Quality.Small), new(Loc.T("Пользовательские"), Quality.Custom),
        ], o.Quality);
        Fill(HeightBox, new[] { 2160, 1440, 1080, 720, 480, 360 }.Select(h => new Choice(h + "p", h))
            .Prepend(new Choice(Loc.T("Как в оригинале"), null)), o.Height);
        Fill(FpsBox, new[] { 24, 25, 30, 50, 60 }.Select(f => new Choice(f + Loc.T(" кадр/с"), f))
            .Prepend(new Choice(Loc.T("Как в оригинале"), null)), o.Fps);
        CrfBox.Text = o.Crf?.ToString() ?? "";
        VideoBitrateBox.Text = o.VideoBitrateK?.ToString() ?? "";
        AudioBitrateBox.Text = o.AudioBitrateK?.ToString() ?? "";
        FolderBox.Text = job.Folder ?? "";
        NameBox.Text = job.CustomName ?? Path.GetFileNameWithoutExtension(job.Output);

        var gif = format.Id == "gif" && videoSource;
        Visible(GifCard, gif);
        StartBox.Text = Timecode.Format(o.Start);
        EndBox.Text = Timecode.Format(o.End);
        Fill(GifFpsBox, new[] { 5, 8, 10, 12, 15, 20, 25 }.Select(f => new Choice(f + " " + Loc.T("кадр/с"), f)),
            o.Fps ?? Gif.DefaultFps);
        Fill(GifWidthBox, new[] { 240, 320, 480, 640, 800, 1080 }.Select(w => new Choice(w + " px", w)),
            o.Width ?? Gif.DefaultWidth);
        ShowGifEstimate(job);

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
            "jpg" => Loc.T("Значение -q:v (2 — лучше, 31 — хуже)"),
            "webp" => Loc.T("Значение -quality (0–100, больше — лучше)"),
            _ => Loc.T("Значение CRF (меньше — лучше)"),
        };
        Visible(VideoBitrateRow, custom && video);
        var hasAudio = format.Kind != MediaKind.Image && media.Audio.Any();
        Visible(AudioBitrateRow, custom && hasAudio);
        Visible(HeightRow, format.Kind != MediaKind.Audio);
        Visible(VideoCard, format.Kind != MediaKind.Audio && !gif);
        VideoHeader.Text = format.Kind == MediaKind.Image ? Loc.T("Изображение") : Loc.T("Видео");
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
            lines.Add(plan.Reencodes ? Loc.T("Будет перекодирование с потерями.") : Loc.T("Без потерь качества."));
            lines.AddRange(plan.Warnings.Select(w => "⚠ " + w));
        }
        NotesText.Text = string.Join("\n", lines);
    }

    // Программные кодеки, которых нет в сборке, тоже видны — с пояснением. Аппаратные показываем только рабочие.
    private IEnumerable<Choice> Codecs(string[] encoders) =>
        encoders.Where(e => _ffmpeg!.Encoders.Contains(e) || !(e.EndsWith("_nvenc") || e.EndsWith("_qsv") || e.EndsWith("_amf")))
            .Select(e => new Choice(CodecTitle(e) + (_ffmpeg!.Encoders.Contains(e) ? "" : Loc.T(" — нет в этой сборке FFmpeg")), e))
            .Prepend(new Choice(Loc.T("Копировать без перекодирования"), "copy"))
            .Prepend(new Choice(Loc.T("Автоматически"), null));

    private static string CodecTitle(string encoder) => encoder switch
    {
        "libx264" => Loc.T("H.264 (процессор)"), "libx265" => Loc.T("H.265/HEVC (процессор)"),
        "libsvtav1" => Loc.T("AV1 SVT (процессор)"), "libaom-av1" => Loc.T("AV1 libaom (медленно)"),
        "libvpx-vp9" => "VP9", "mpeg4" => "MPEG-4", "libmp3lame" => "MP3", "aac" => "AAC", "libopus" => "Opus",
        "libvorbis" => "Vorbis", "flac" => "FLAC", "alac" => "ALAC", "ac3" => "AC-3",
        "pcm_s16le" => Loc.T("PCM 16 бит"), "pcm_s24le" => Loc.T("PCM 24 бит"),
        _ when encoder.EndsWith("_nvenc") => encoder + Loc.T(" (видеокарта NVIDIA)"),
        _ when encoder.EndsWith("_qsv") => encoder + Loc.T(" (графика Intel)"),
        _ when encoder.EndsWith("_amf") => encoder + Loc.T(" (видеокарта AMD)"),
        _ => encoder,
    };

    private static string Describe(MediaInfo media)
    {
        var lines = new List<string> { Path.GetFileName(media.Path), Loc.T("Формат: ") + media.Container };
        foreach (var v in media.Video)
            lines.Add(Loc.T("Видео: {0}, {1}×{2}", v.Codec, v.Width, v.Height) + (media.Kind == MediaKind.Video && v.Fps > 0 ? Loc.T(", {0:0.##} кадр/с", v.Fps) : ""));
        foreach (var a in media.Audio) lines.Add(Loc.T("Звук: {0}, {1} Гц, каналов: {2}", a.Codec, a.SampleRate, a.Channels));
        if (media.Kind != MediaKind.Image && media.Duration > 0) lines.Add(Loc.T("Длительность: ") + ConversionQueue.Time(TimeSpan.FromSeconds(media.Duration)));
        lines.Add(Loc.T("Размер: {0:0.0} МБ", media.Size / 1048576.0));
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
        if (format == "gif" && !formatChanged && job.Media.Kind == MediaKind.Video)
        {
            // Непонятное время передаётся как -1 и отклоняется проверкой фрагмента с объяснением.
            var startOk = Timecode.TryParse(StartBox.Text, out var start);
            var endOk = Timecode.TryParse(EndBox.Text, out var end);
            job.Options = job.Options with
            {
                Height = null,
                Fps = (int?)Value(GifFpsBox),
                Width = (int?)Value(GifWidthBox),
                Start = startOk ? start : -1,
                End = endOk ? end : -1,
            };
        }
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

    // ---------- GIF: оценка и предпросмотр ----------

    private void ShowGifEstimate(Job job)
    {
        if (job.Plan is null || job.Options.Format != "gif" || job.Media.Kind != MediaKind.Video)
        {
            GifEstimateText.Text = "";
            return;
        }
        GifEstimateText.Text = Loc.T("Грубая оценка размера: около {0} МБ.",
            (Gif.EstimateBytes(job.Media, job.Options) / 1048576.0).ToString("0.#"));
    }

    private void StopPreview()
    {
        _preview?.Cancel();
        _preview = null;
        _animation.Stop();
        PreviewImage.Source = null;
        PreviewImage.Visibility = Visibility.Collapsed;
        PreviewButton.IsEnabled = true;
    }

    private async void Preview_Click(object sender, RoutedEventArgs e)
    {
        if (JobList.SelectedItem is not Job { Editable: true, Plan: not null } job || _ffmpeg is null) return;
        StopPreview();
        var source = _preview = new CancellationTokenSource();
        var token = source.Token;
        PreviewButton.IsEnabled = false;
        GifEstimateText.Text = Loc.T("Создаётся пробный фрагмент…");
        try
        {
            var options = job.Options;
            var bytes = await Gif.MeasureAsync(_ffmpeg, job.Media, options, token);
            var preview = await Gif.PreviewAsync(_ffmpeg, job.Media, options, token);
            if (token.IsCancellationRequested) return;
            GifEstimateText.Text = Loc.T("Оценка по пробному фрагменту: около {0} МБ.", (bytes / 1048576.0).ToString("0.#"))
                + (bytes > Gif.LargeBytes ? "\n⚠ " + Loc.T("Это большой GIF. Сократите фрагмент, ширину или частоту кадров.") : "");
            Animate(preview, options.Fps ?? Gif.DefaultFps);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error) when (error is ConversionException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            GifEstimateText.Text = "⚠ " + error.Message;
        }
        finally
        {
            if (_preview == source) PreviewButton.IsEnabled = true;
        }
    }

    private void Animate(IReadOnlyList<byte[]> pictures, int fps)
    {
        var frames = pictures.Select(bytes =>
        {
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }).ToList();
        if (frames.Count == 0) return;
        var index = 0;
        PreviewImage.Source = frames[0];
        PreviewImage.Visibility = Visibility.Visible;
        _animation.Interval = TimeSpan.FromSeconds(1.0 / fps);
        _animation.Tick += Next;
        _animation.Start();

        void Next(object? sender, EventArgs e)
        {
            // Остановленный таймер мог получить новый предпросмотр: старый обработчик отписывается.
            if (PreviewImage.Source != frames[index]) { _animation.Tick -= Next; return; }
            index = (index + 1) % frames.Count;
            PreviewImage.Source = frames[index];
        }
    }

    public static void Fill(ComboBox box, IEnumerable<Choice> choices, object? selected)
    {
        var list = choices.ToList();
        box.ItemsSource = list;
        box.SelectedItem = list.FirstOrDefault(c => Equals(c.Value, selected)) ?? list.FirstOrDefault();
    }

    public static object? Value(ComboBox box) => (box.SelectedItem as Choice)?.Value;

    private static int? Number(TextBox box) =>
        string.IsNullOrWhiteSpace(box.Text) ? null
        : int.TryParse(box.Text.Trim(), out var n) ? n : -1; // -1 отклоняется проверкой диапазона

    private static void Visible(UIElement element, bool visible) =>
        element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    private void Error(string message) =>
        MessageBox.Show(this, message, Caption, MessageBoxButton.OK, MessageBoxImage.Error);

    // ---------- Кнопки ----------

    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();

    public void OpenSettings()
    {
        if (_settingsWindow is not null) { _settingsWindow.Activate(); return; }
        _settingsWindow = new SettingsWindow(_queue) { Owner = this };
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    private void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        var all = MediaInfo.VideoExtensions.Concat(MediaInfo.AudioExtensions).Concat(MediaInfo.ImageExtensions)
            .Concat(MediaInfo.VectorExtensions);
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            Filter = Loc.T("Медиафайлы|") + string.Join(';', all.Select(x => "*." + x)) + Loc.T("|Все файлы|*.*"),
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

    private void SkipConfirm_Click(object sender, RoutedEventArgs e)
    {
        _queue.Settings.SkipReencodeConfirmation = SkipConfirm.IsChecked == true;
        try { _queue.Settings.Save(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Error(error.Message); }
    }
}

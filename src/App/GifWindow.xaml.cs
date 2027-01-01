using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace FFmpegConverter.App;

/// <summary>Выбор фрагмента видео для GIF: ползунки, ввод времени, кадры начала и конца, предпросмотр.</summary>
public partial class GifWindow : Window
{
    private readonly FFmpeg _ffmpeg;
    private readonly MediaInfo _media;
    private readonly FramePlayer _player;
    private readonly DispatcherTimer _frameDelay = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private CancellationTokenSource? _frames;
    private CancellationTokenSource? _preview;
    private bool _loading = true;

    /// <summary>Выбранные параметры; null, пока не нажата кнопка «Создать GIF».</summary>
    public ConversionOptions? Result { get; private set; }

    public GifWindow(FFmpeg ffmpeg, MediaInfo media, ConversionOptions? initial = null)
    {
        InitializeComponent();
        _ffmpeg = ffmpeg;
        _media = media;
        _player = new FramePlayer(PreviewImage);
        var options = initial is { Format: "gif" } ? initial : new ConversionOptions("gif");
        NameText.Text = Path.GetFileName(media.Path);
        MainWindow.Fill(FpsBox, new[] { 5, 8, 10, 12, 15, 20, 25 }.Select(f => new Choice(f + " " + Loc.T("кадр/с"), f)),
            options.Fps ?? Gif.DefaultFps);
        MainWindow.Fill(WidthBox, new[] { 240, 320, 480, 640, 800, 1080 }.Select(w => new Choice(w + " px", w)),
            options.Width ?? Gif.DefaultWidth);
        MainWindow.Fill(QualityBox,
        [
            new(Loc.T("Максимальное"), Quality.Maximum), new(Loc.T("Высокое"), Quality.High),
            new(Loc.T("Сбалансированное"), Quality.Balanced), new(Loc.T("Маленький файл"), Quality.Small),
        ], options.Quality);

        var duration = media.Duration;
        StartSlider.IsEnabled = EndSlider.IsEnabled = duration > 0;
        StartSlider.Maximum = EndSlider.Maximum = Math.Max(duration, 1);
        StartSlider.Value = options.Start ?? 0;
        EndSlider.Value = options.End ?? (duration > 0 ? duration : 1);
        StartBox.Text = Timecode.Format(options.Start ?? 0);
        EndBox.Text = Timecode.Format(options.End ?? (duration > 0 ? Math.Floor(duration * 1000) / 1000 : null));

        _frameDelay.Tick += async (_, _) => { _frameDelay.Stop(); await ShowFramesAsync(); };
        Closed += (_, _) => { _frameDelay.Stop(); _frames?.Cancel(); _preview?.Cancel(); _player.Stop(); };
        Loaded += (_, _) => StartBox.Focus();
        Appearance.Paint(this);
        _loading = false;
        Update();
    }

    /// <summary>Параметры из полей; исключение с объяснением, если время введено неверно.</summary>
    private ConversionOptions Read()
    {
        if (!Timecode.TryParse(StartBox.Text, out var start) || !Timecode.TryParse(EndBox.Text, out var end))
            throw new ConversionException(Loc.T("Введите время в формате ЧЧ:ММ:СС."));
        if (_media.Duration > 0 && (start >= _media.Duration || end > _media.Duration + 0.5))
            throw new ConversionException(Loc.T("Время выходит за длительность видео ({0}).", Timecode.Format(Math.Round(_media.Duration, 2))));
        var options = new ConversionOptions("gif")
        {
            Start = start,
            End = end,
            Fps = (int?)MainWindow.Value(FpsBox),
            Width = (int?)MainWindow.Value(WidthBox),
            Quality = (Quality)MainWindow.Value(QualityBox)!,
        };
        Gif.Fragment(_media, options);
        return options;
    }

    private void Update()
    {
        _player.Stop();
        _preview?.Cancel();
        try
        {
            var options = Read();
            var (_, length) = Gif.Fragment(_media, options);
            LengthText.Text = length is double l ? Loc.T("Длительность фрагмента: {0}", Timecode.Format(Math.Round(l, 2))) : "";
            var estimate = Gif.EstimateBytes(_media, options);
            EstimateText.Text = Loc.T("Грубая оценка размера: около {0} МБ.", (estimate / 1048576.0).ToString("0.#"))
                + (estimate > Gif.LargeBytes || length > Gif.LongSeconds
                    ? "\n⚠ " + Loc.T("Это большой GIF. Сократите фрагмент, ширину или частоту кадров.") : "");
            ErrorText.Text = "";
            CreateButton.IsEnabled = PreviewButton.IsEnabled = true;
            _frameDelay.Stop();
            _frameDelay.Start();
        }
        catch (ConversionException error)
        {
            LengthText.Text = EstimateText.Text = "";
            ErrorText.Text = "⚠ " + error.Message;
            CreateButton.IsEnabled = PreviewButton.IsEnabled = false;
        }
    }

    private async Task ShowFramesAsync()
    {
        _frames?.Cancel();
        var source = _frames = new CancellationTokenSource();
        try
        {
            var options = Read();
            var (start, length) = Gif.Fragment(_media, options);
            var first = await Gif.FrameAsync(_ffmpeg, _media, start, source.Token);
            // Кадр на самом конце файла часто отсутствует: берётся чуть раньше.
            var last = await Gif.FrameAsync(_ffmpeg, _media, Math.Max(start, start + (length ?? 0) - 0.2), source.Token);
            if (source.IsCancellationRequested) return;
            StartImage.Source = first is null ? null : FramePlayer.Decode(first);
            EndImage.Source = last is null ? null : FramePlayer.Decode(last);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is ConversionException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Error("Кадр предпросмотра", error);
            ErrorText.Text = "⚠ " + error.Message;
        }
    }

    private void Slider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _loading = true;
        var value = Math.Floor(e.NewValue * 10) / 10;
        if (sender == StartSlider)
        {
            StartBox.Text = Timecode.Format(value);
            if (EndSlider.Value <= value) { EndSlider.Value = Math.Min(value + 1, EndSlider.Maximum); EndBox.Text = Timecode.Format(EndSlider.Value); }
        }
        else
        {
            EndBox.Text = Timecode.Format(value);
            if (StartSlider.Value >= value) { StartSlider.Value = Math.Max(value - 1, 0); StartBox.Text = Timecode.Format(StartSlider.Value); }
        }
        _loading = false;
        Update();
    }

    private void Time_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        _loading = true;
        if (Timecode.TryParse(((TextBox)sender).Text, out var seconds) && seconds is double value)
            (sender == StartBox ? StartSlider : EndSlider).Value = value;
        _loading = false;
        Update();
    }

    // После ухода из поля краткая запись «1:30» показывается полностью: 00:01:30.
    private void Time_LostFocus(object sender, RoutedEventArgs e)
    {
        var box = (TextBox)sender;
        if (!Timecode.TryParse(box.Text, out var seconds) || seconds is null) return;
        _loading = true;
        box.Text = Timecode.Format(seconds);
        _loading = false;
    }

    private void Option_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) Update();
    }

    // Enter переходит к следующему полю; из «Качества» — к кнопке «Создать GIF».
    private void Enter_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        UIElement next = sender == StartBox ? EndBox : sender == EndBox ? FpsBox
            : sender == FpsBox ? WidthBox : sender == WidthBox ? QualityBox : CreateButton;
        next.Focus();
        if (next is TextBox box) box.SelectAll();
    }

    private async void Preview_Click(object sender, RoutedEventArgs e)
    {
        _player.Stop();
        _preview?.Cancel();
        var source = _preview = new CancellationTokenSource();
        PreviewButton.IsEnabled = false;
        try
        {
            var options = Read();
            EstimateText.Text = Loc.T("Создаётся пробный фрагмент…");
            var bytes = await Gif.MeasureAsync(_ffmpeg, _media, options, source.Token);
            var frames = await Gif.PreviewAsync(_ffmpeg, _media, options, source.Token);
            if (source.IsCancellationRequested) return;
            EstimateText.Text = Loc.T("Оценка по пробному фрагменту: около {0} МБ.", (bytes / 1048576.0).ToString("0.#"))
                + (bytes > Gif.LargeBytes ? "\n⚠ " + Loc.T("Это большой GIF. Сократите фрагмент, ширину или частоту кадров.") : "");
            _player.Play(frames, options.Fps ?? Gif.DefaultFps);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is ConversionException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Error("Предпросмотр GIF", error);
            EstimateText.Text = "⚠ " + error.Message;
        }
        finally
        {
            if (_preview == source) PreviewButton.IsEnabled = true;
        }
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        try { Result = Read(); }
        catch (ConversionException error) { ErrorText.Text = "⚠ " + error.Message; return; }
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

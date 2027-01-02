using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace FFmpegConverter.App;

/// <summary>Формат и кодеки выбранных файлов. Несколько файлов из Проводника собираются в одно окно.</summary>
public partial class InfoWindow : Window
{
    private readonly ConversionQueue _queue;
    private readonly CancellationTokenSource _closing = new();
    private Task _last = Task.CompletedTask;
    /// <summary>Разделы отчёта по файлам: общие свойства и появляющиеся позже технические.</summary>
    private readonly List<string[]> _sections = [];

    public InfoWindow(ConversionQueue queue)
    {
        InitializeComponent();
        _queue = queue;
        Appearance.Paint(this);
        Closed += (_, _) => _closing.Cancel();
    }

    public void Add(IEnumerable<string> files)
    {
        foreach (var file in files)
        {
            // Общие свойства показываются сразу и не ждут ни FFmpeg, ни других файлов.
            var section = new[] { "", "" };
            _sections.Add(section);
            try
            {
                section[0] = FileReport.Basic(file);
                if (!FileReport.HasTechnical(file)) continue;
            }
            catch (Exception error) when (error is ConversionException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                Log.Error("Сведения о файле " + file, error);
                section[0] = Path.GetFileName(file) + Environment.NewLine + error.Message;
                continue;
            }
            section[1] = Loc.T("Читаю технические сведения…");
            _last = AddAsync(_last, file, section);
        }
        Render();
    }

    // По одному: выбор сотни файлов не должен запускать сотню ffprobe сразу.
    private async Task AddAsync(Task previous, string file, string[] section)
    {
        await previous;
        if (_closing.IsCancellationRequested) return;
        try
        {
            // Ждём только поиск FFmpeg: другие программы для сведений не нужны.
            await _queue.FfmpegSearch.WaitAsync(_closing.Token);
            section[1] = await FileReport.TechnicalAsync(file, _queue.FFmpeg, _closing.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error)
        {
            // Ошибка показывается вместо технических сведений и записывается в журнал.
            Log.Error("Сведения о файле " + file, error);
            section[1] = error.Message;
        }
        Render();
    }

    private void Render() => ReportBox.Text = string.Join(
        Environment.NewLine + new string('─', 30) + Environment.NewLine,
        _sections.Select(s => s[1].Length == 0 ? s[0] : s[0] + Environment.NewLine + Environment.NewLine + s[1]));

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(ReportBox.Text); }
        catch (ExternalException error) // буфер обмена занят другой программой
        {
            Log.Error("Буфер обмена", error);
            MessageBox.Show(this, error.Message, "FFmpeg Converter");
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

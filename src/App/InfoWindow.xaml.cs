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

    public InfoWindow(ConversionQueue queue)
    {
        InitializeComponent();
        _queue = queue;
        Appearance.Paint(this);
        Closed += (_, _) => _closing.Cancel();
    }

    public void Add(IEnumerable<string> files)
    {
        foreach (var file in files) _last = AddAsync(_last, file);
    }

    // По одному: выбор сотни файлов не должен запускать сотню ffprobe сразу.
    private async Task AddAsync(Task previous, string file)
    {
        await previous;
        if (_closing.IsCancellationRequested) return;
        string text;
        try
        {
            await _queue.ToolsReady;
            text = await FileReport.BuildAsync(file, _queue.FFmpeg, _closing.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error)
        {
            // Ошибка одного файла показывается вместо его отчёта и записывается в журнал.
            Log.Error("Сведения о файле " + file, error);
            text = Path.GetFileName(file) + Environment.NewLine + error.Message;
        }
        ReportBox.Text += (ReportBox.Text.Length > 0 ? Environment.NewLine + new string('─', 30) + Environment.NewLine : "") + text;
    }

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

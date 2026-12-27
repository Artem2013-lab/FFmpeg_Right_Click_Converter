using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;

namespace FFmpegConverter.App;

/// <summary>Небольшое окно для операций из контекстного меню. Закрывается само после успеха.</summary>
public partial class ProgressWindow : Window
{
    private readonly ConversionQueue _queue;
    private readonly List<string> _errors = [];
    private readonly DispatcherTimer _closeTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _closed;

    public ProgressWindow(ConversionQueue queue)
    {
        InitializeComponent();
        _queue = queue;
        _queue.Changed += Refresh;
        _closeTimer.Tick += (_, _) => { _closeTimer.Stop(); Close(); };
        Refresh();
    }

    public void AddError(string message)
    {
        _errors.Add(message);
        Refresh();
    }

    private List<Job> Jobs => _queue.Jobs.Where(j => j.Quick).ToList();

    private void Refresh()
    {
        if (_closed) return;
        var jobs = Jobs;
        var running = jobs.FirstOrDefault(j => j.State == JobState.Running);
        var waiting = running is null ? jobs.FirstOrDefault(j => j.State == JobState.Waiting) : null;
        var ready = jobs.FirstOrDefault(j => j.State == JobState.Ready);
        var active = running ?? waiting ?? ready;
        var failed = jobs.Where(j => j.State == JobState.Failed).ToList();
        var finished = active is null && _queue.PendingQuick == 0;
        var problems = _errors.Concat(failed.Select(j => $"{j.Name}\n{j.Message}")).ToList();
        var shown = active ?? failed.LastOrDefault() ?? jobs.LastOrDefault();

        CounterText.Text = jobs.Count > 1
            ? $"Файл {Math.Min(jobs.Count, jobs.Count(j => j.State is JobState.Done or JobState.Failed or JobState.Cancelled) + 1)} из {jobs.Count}"
            : "";
        NameText.Text = shown?.Name ?? (problems.Count > 0 ? "Не удалось выполнить" : "Подготовка…");
        NameText.ToolTip = shown?.Media.Path;

        ConfirmPanel.Visibility = waiting is null ? Visibility.Collapsed : Visibility.Visible;
        if (waiting is not null)
        {
            var notes = new List<string>();
            if (waiting.Plan?.Reencodes == true) notes.Add("Файл будет перекодирован с потерями.");
            notes.AddRange(waiting.Plan?.Warnings ?? []);
            if (ConversionQueue.MayLackSpace(waiting, out var space)) notes.Add(space);
            ConfirmText.Text = string.Join("\n", notes);
            SkipBox.Visibility = waiting.Plan?.Warnings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        StageText.Text = running?.Stage
            ?? (waiting is not null ? "Требуется подтверждение"
            : !finished ? "Анализ файла"
            : problems.Count > 0 ? "Завершено с ошибками"
            : jobs.Count > 0 && jobs.All(j => j.State == JobState.Cancelled) ? "Отменено"
            : "Готово");
        Progress.IsIndeterminate = running?.Indeterminate ?? (!finished && waiting is null);
        Progress.Value = running?.Percent ?? (finished && shown?.State == JobState.Done ? 100 : 0);
        TimingText.Text = running?.Timing
            ?? (finished && shown?.State == JobState.Done ? $"Сохранено: {shown.Output}" : "");

        ErrorBox.Visibility = problems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ErrorBox.Text = string.Join("\n\n", problems);
        OpenMainButton.Visibility = finished && failed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        LogBox.Text = shown?.Log.ToString() ?? "";
        CancelButton.Content = finished ? "Закрыть" : "Отмена";

        // Само закрывается только после полного успеха (или отмены); ошибка остаётся на экране.
        var close = finished && problems.Count == 0 && jobs.Count > 0;
        if (close && !_closeTimer.IsEnabled && !Details.IsExpanded) _closeTimer.Start();
        if (!close) _closeTimer.Stop();
    }

    private void Continue_Click(object sender, RoutedEventArgs e)
    {
        var job = Jobs.FirstOrDefault(j => j.State == JobState.Waiting);
        if (job is null) return;
        if (SkipBox.IsChecked == true && job.Plan?.Warnings.Count == 0)
        {
            _queue.Settings.SkipReencodeConfirmation = true;
            _queue.Settings.Save();
            foreach (var other in Jobs.Where(j => j != job && j.State == JobState.Waiting && j.Plan?.Warnings.Count == 0).ToList())
                _queue.Start(other);
        }
        _queue.Start(job);
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        if (Jobs.FirstOrDefault(j => j.State == JobState.Waiting) is { } job) _queue.Skip(job);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (Jobs.Any(j => j.State is JobState.Running or JobState.Ready or JobState.Waiting) || _queue.PendingQuick > 0)
            _queue.CancelWhere(j => j.Quick);
        else
            Close();
    }

    private void OpenMain_Click(object sender, RoutedEventArgs e)
    {
        ((App)Application.Current).ShowMain();
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = App.BlocksClose(this, _queue);
        base.OnClosing(e);
        if (e.Cancel) return;
        _closed = true;
        _closeTimer.Stop();
        _queue.Changed -= Refresh;
        // Неподтверждённые задачи без окна никто не увидит.
        foreach (var job in Jobs.Where(j => j.State == JobState.Waiting).ToList()) _queue.Skip(job);
    }
}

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
        // Итоги прошлых запусков не должны попадать в новое окно и мешать ему закрыться.
        foreach (var old in Jobs.Where(j => j.State is JobState.Done or JobState.Failed or JobState.Cancelled).ToList())
            old.Quick = false;
        _queue.Changed += Refresh;
        Appearance.Paint(this);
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
            ? Loc.T("Файл {0} из {1}", Math.Min(jobs.Count, jobs.Count(j => j.State is JobState.Done or JobState.Failed or JobState.Cancelled) + 1), jobs.Count)
            : "";
        NameText.Text = shown?.Name ?? (problems.Count > 0 ? Loc.T("Не удалось выполнить") : Loc.T("Подготовка…"));
        NameText.ToolTip = shown?.SourcePath;

        ConfirmPanel.Visibility = waiting is null ? Visibility.Collapsed : Visibility.Visible;
        if (waiting is not null)
        {
            var notes = new List<string>();
            if (waiting.Plan?.Reencodes == true) notes.Add(Loc.T("Файл будет перекодирован с потерями."));
            notes.AddRange(waiting.Warnings);
            if (ConversionQueue.MayLackSpace(waiting, out var space)) notes.Add(space);
            ConfirmText.Text = string.Join("\n", notes);
            SkipBox.Visibility = waiting.Media is not null && waiting.Plan?.Warnings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        StageText.Text = running?.Stage
            ?? (waiting is not null ? Loc.T("Требуется подтверждение")
            : !finished ? Loc.T("Анализ файла")
            : problems.Count > 0 ? Loc.T("Завершено с ошибками")
            : jobs.Count > 0 && jobs.All(j => j.State == JobState.Cancelled) ? Loc.T("Отменено")
            : Loc.T("Готово"));
        Progress.IsIndeterminate = running?.Indeterminate ?? (!finished && waiting is null);
        Progress.Value = running?.Percent ?? (finished && shown?.State == JobState.Done ? 100 : 0);
        TimingText.Text = running?.Timing
            ?? (finished && shown?.State == JobState.Done ? Loc.T("Сохранено: {0}", shown.Output) : "");

        ErrorBox.Visibility = problems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ErrorBox.Text = string.Join("\n\n", problems);
        // GIF из длинного видео удобнее сначала обрезать в основном окне.
        var trim = waiting is { Options.Format: "gif", Media.Kind: MediaKind.Video };
        OpenMainButton.Visibility = trim || finished && failed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Details.Visibility = shown is null ? Visibility.Collapsed : Visibility.Visible;
        LogBox.Text = shown is null ? ""
            : shown.Log.Length == 0 ? shown.Summary : shown.Summary + Environment.NewLine + Environment.NewLine + shown.Log;
        CancelButton.Content = finished ? Loc.T("Закрыть") : Loc.T("Отмена");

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
            try { _queue.Settings.Save(); }
            catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
            {
                Log.Error("Не удалось сохранить настройки", error);
                AddError(error.Message);
            }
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
        {
            _queue.CancelPending();
            _queue.CancelWhere(j => j.Quick);
        }
        else
            Close();
    }

    private void OpenMain_Click(object sender, RoutedEventArgs e)
    {
        // Задачи переходят в основное окно и не отменяются вместе с этим.
        foreach (var job in Jobs) job.Quick = false;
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

using System.ComponentModel;
using System.IO;
using System.Text;

namespace FFmpegConverter.App;

public enum JobState { Waiting, Ready, Running, Done, Failed, Cancelled }

/// <summary>Одна задача очереди.</summary>
public sealed class Job : INotifyPropertyChanged
{
    public required MediaInfo Media { get; init; }
    public required ConversionOptions Options { get; set; }
    /// <summary>Запущена пунктом контекстного меню и показывается в окне прогресса.</summary>
    public bool Quick { get; set; }
    public string? Folder { get; set; }
    public string? CustomName { get; set; }
    public ConversionPlan? Plan { get; set; }
    public string? PlanError { get; set; }
    public string Output { get; set; } = "";

    private JobState _state = JobState.Waiting;
    private string _message = "";
    private double _percent;

    public JobState State { get => _state; set { _state = value; Changed(); } }
    public string Message { get => _message; set { _message = value; Changed(); } }
    public double Percent { get => _percent; set { _percent = value; Changed(); } }

    public string Stage { get; set; } = "";
    public string Timing { get; set; } = "";
    public bool Indeterminate { get; set; }
    public StringBuilder Log { get; } = new();

    public bool Editable => State is JobState.Waiting or JobState.Failed or JobState.Cancelled;
    public string Name => Path.GetFileName(Media.Path);
    public string Target => Output.Length == 0 ? "" : "→ " + Path.GetFileName(Output);
    public string Status => State switch
    {
        JobState.Waiting => PlanError ?? Loc.T("Ожидает запуска"),
        JobState.Ready => Loc.T("В очереди"),
        JobState.Running => Stage,
        JobState.Done => Loc.T("Готово"),
        JobState.Cancelled => Loc.T("Отменено"),
        _ => Loc.T("Ошибка: ") + Message.Split('\n')[0],
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    public void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}

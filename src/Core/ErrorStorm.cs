namespace FFmpegConverter;

/// <summary>
/// Различает одиночную ошибку интерфейса и лавину: если окно не может нарисоваться, WPF повторяет одну и ту же
/// ошибку на каждом проходе разметки, и программу остаётся только снять в диспетчере задач.
/// </summary>
public sealed class ErrorStorm
{
    public const int Limit = 10;
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(5);
    /// <summary>Столько одинаковых записей подряд попадает в журнал, чтобы повторы не вытеснили причину.</summary>
    public const int Logged = 3;

    private readonly Queue<DateTime> _times = new();
    private string? _last;
    private int _same;

    /// <returns>Log — записать в журнал; Storm — ошибки идут лавиной.</returns>
    public (bool Log, bool Storm) Register(DateTime now, string signature)
    {
        _times.Enqueue(now);
        while (now - _times.Peek() > Window) _times.Dequeue();
        _same = signature == _last ? _same + 1 : 1;
        _last = signature;
        return (_same <= Logged, _times.Count >= Limit);
    }
}

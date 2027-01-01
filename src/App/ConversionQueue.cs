using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;

namespace FFmpegConverter.App;

/// <summary>
/// Общая очередь для главного окна и окна прогресса. Все методы вызываются из потока интерфейса.
/// </summary>
public sealed class ConversionQueue
{
    private Task _incoming;
    private bool _running;
    private CancellationTokenSource? _current;

    public ConversionQueue()
    {
        Workspace.Root = Settings.TempFolder;
        ToolsReady = _incoming = FindToolsAsync();
    }

    /// <summary>Первый поиск инструментов.</summary>
    public Task ToolsReady { get; }

    private readonly Dictionary<ToolId, ToolStatus> _tools = [];

    public IReadOnlyDictionary<ToolId, ToolStatus> Tools => _tools;
    /// <summary>Спрашивает пароль архива: (имя, пояснение) → пароль или null.</summary>
    public Func<string, string, string?>? AskPassword { get; set; }

    /// <summary>Заново ищет все инструменты с учётом путей из настроек.</summary>
    public async Task FindToolsAsync()
    {
        await FindFfmpegAsync();
        var found = await Task.WhenAll(
            ExternalTools.LocateAsync(ToolId.LibreOffice, Settings.LibreOfficePath),
            ExternalTools.LocateAsync(ToolId.SevenZip, Settings.SevenZipPath),
            ExternalTools.LocateAsync(ToolId.Inkscape, Settings.InkscapePath));
        foreach (var tool in found) _tools[tool.Id] = tool;
        Changed?.Invoke();
    }

    public ObservableCollection<Job> Jobs { get; } = [];
    public Settings Settings { get; } = Settings.Load();
    public FFmpeg? FFmpeg { get; private set; }
    public Job? Current { get; private set; }
    public bool IsRunning => _running;
    /// <summary>Сколько файлов из меню ещё читается.</summary>
    public int PendingQuick { get; private set; }
    public string FfmpegStatus { get; private set; } = Loc.T("Поиск FFmpeg…");

    /// <summary>Что-то изменилось: список, состояние задачи, прогресс или FFmpeg.</summary>
    public event Action? Changed;
    /// <summary>Файл не удалось добавить: (пояснение, запущено ли из меню).</summary>
    public event Action<string, bool>? AddFailed;

    /// <summary>Очередь отработала: true — без ошибок.</summary>
    public event Action<bool>? Finished;

    public void RecalculateAll()
    {
        foreach (var job in Jobs.Where(j => j.Media is not null && j.Editable))
            Recalculate(job);
        if (FFmpeg is not null) FfmpegStatus = FFmpeg.Version;
        Changed?.Invoke();
    }

    public Task WhenIdle => _incoming;

    public async Task FindFfmpegAsync()
    {
        FfmpegStatus = Loc.T("Поиск FFmpeg…");
        Changed?.Invoke();
        try
        {
            FFmpeg = await FFmpeg.LocateAsync(Settings.FfmpegDirectory);
            FfmpegStatus = FFmpeg?.Version ?? Loc.T("FFmpeg не найден. Установите: winget install Gyan.FFmpeg");
        }
        catch (Exception e)
        {
            FFmpeg = null;
            FfmpegStatus = Loc.T("Ошибка проверки FFmpeg: ") + e.Message;
        }
        Changed?.Invoke();
    }

    public void Add(string? operationId, string[] files, bool quick)
    {
        if (files.Length == 0) return;
        if (quick) PendingQuick += files.Length;
        _incoming = AddAsync(_incoming, operationId, files, quick);
        Changed?.Invoke();
    }

    /// <summary>Задача с уже выбранными параметрами (окно фрагмента GIF, векторизация из главного окна).</summary>
    public void AddPrepared(Job job)
    {
        Jobs.Add(job);
        if (job.Media is not null) Recalculate(job);
        Start(job);
    }

    private async Task AddAsync(Task previous, string? operationId, string[] files, bool quick)
    {
        await previous;
        if (FFmpeg is null) await FindFfmpegAsync();
        var operation = Presets.Operations.FirstOrDefault(o => o.Id == operationId);
        foreach (var file in files)
        {
            try
            {
                if (CreateToolJob(operationId, file, quick) is { } toolJob)
                {
                    Jobs.Add(toolJob);
                    if (quick) Start(toolJob); // исходный файл не меняется и ничего не перезаписывается
                    continue;
                }
                if (FFmpeg is null)
                    throw new ConversionException(Loc.T("FFmpeg не найден. Установите его (winget install Gyan.FFmpeg) или укажите папку: «Настройки» → «Инструменты»."));
                if (FileHandlers.Extension(file) == "svg" && FileHandlers.SvgUnavailable(FFmpeg, null) is { } reason)
                    throw new ConversionException(reason);
                var media = await MediaInfo.ProbeAsync(FFmpeg, file);
                var job = new Job { Media = media, Quick = quick, Options = Presets.OptionsFor(operationId, media, FFmpeg) };
                Recalculate(job);
                if (job.Plan is null && quick) throw new ConversionException(job.PlanError ?? Loc.T("Настройки некорректны."));
                Jobs.Add(job);

                // Быстрый пункт стартует сам, если терять нечего; иначе ждёт подтверждения.
                if (operation is { OpensSettings: false } && job.Plan is { } plan && plan.Warnings.Count == 0
                    && (!plan.Reencodes || Settings.SkipReencodeConfirmation) && !MayLackSpace(job, out _))
                    Start(job);
            }
            catch (Exception e)
            {
                Log.Error("Не удалось добавить " + file, e);
                AddFailed?.Invoke($"{Path.GetFileName(file)}\n{e.Message}", quick);
            }
            finally
            {
                if (quick) PendingQuick--;
                Changed?.Invoke();
            }
        }
    }

    /// <summary>null — файл обрабатывает FFmpeg.</summary>
    private Job? CreateToolJob(string? operationId, string file, bool quick)
    {
        var operation = FileHandlers.Operation(operationId);
        IFileHandler? handler;
        if (operation is not null) handler = FileHandlers.For(operation);
        else if (operationId is not null) return null;
        else
        {
            handler = FileHandlers.Find(file);
            // SVG: Inkscape, если он есть; иначе FFmpeg с librsvg.
            if (handler?.Category == FileCategory.Svg && _tools.GetValueOrDefault(ToolId.Inkscape)?.Found != true)
                return null;
        }
        if (handler is null) return null;
        var operations = handler.OperationsFor(file);
        if (operation is not null && operations.All(o => o.Id != operation.Id) || operations.Count == 0)
            throw new ConversionException(Loc.T("Операция не подходит для этого файла."));
        return new Job { Task = new ToolTask(operation?.Id ?? operations[0].Id, [Path.GetFullPath(file)]), Handler = handler, Quick = quick };
    }

    public void Recalculate(Job job)
    {
        job.PlanError = null;
        if (job.Media is null) { job.Changed(); return; }
        try
        {
            job.Plan = ArgumentBuilder.Build(job.Media, job.Options, FFmpeg!);
            var reserved = Jobs.Where(j => j != job && j.State != JobState.Done && j.Media is not null).Select(j => j.Output).Where(o => o.Length > 0);
            job.Output = OutputPath.Suggest(job.Media.Path, job.Folder, job.CustomName, job.Options.Format, reserved);
        }
        catch (Exception e) when (e is ConversionException or ArgumentException or IOException)
        {
            job.Plan = null;
            job.Output = "";
            job.PlanError = e.Message;
        }
        job.Changed();
    }

    public static bool MayLackSpace(Job job, out string warning)
    {
        if (job.Media is null) { warning = ""; return false; }
        var needed = Converter.EstimateSize(job.Media, job.Options);
        var free = job.Output.Length == 0 ? null : Converter.FreeSpace(job.Output);
        warning = free < needed
            ? Loc.T("Может не хватить места: нужно около {0} МБ, свободно {1} МБ.", needed >> 20, free >> 20) : "";
        return free < needed;
    }

    public void Start(Job job)
    {
        job.State = JobState.Ready;
        job.Message = "";
        job.Percent = 0;
        Changed?.Invoke();
        if (!_running) _ = RunAllAsync();
    }

    public void Skip(Job job)
    {
        job.State = JobState.Cancelled;
        Changed?.Invoke();
    }

    public void CancelCurrent() => _current?.Cancel();

    public void CancelWhere(Func<Job, bool> filter)
    {
        foreach (var job in Jobs.Where(j => j.State is JobState.Ready or JobState.Waiting && filter(j)).ToList())
            job.State = JobState.Cancelled;
        if (Current is not null && filter(Current)) _current?.Cancel();
        Changed?.Invoke();
    }

    /// <summary>Отменяет всё и ждёт, пока FFmpeg остановится и временный файл будет удалён.</summary>
    public async Task StopAsync()
    {
        CancelWhere(_ => true);
        while (_running) await Task.Delay(100);
    }

    private async Task RunAllAsync()
    {
        _running = true;
        int done = 0, failed = 0;
        try
        {
            while (Jobs.FirstOrDefault(j => j.State == JobState.Ready) is { } job)
            {
                await RunAsync(job);
                if (job.State == JobState.Done) done++;
                if (job.State == JobState.Failed) failed++;
            }
        }
        finally
        {
            _running = false;
            if (done + failed > 0) Finished?.Invoke(failed == 0);
            Changed?.Invoke();
        }
    }

    private async Task RunAsync(Job job)
    {
        using var cancellation = new CancellationTokenSource();
        _current = cancellation;
        Current = job;
        job.Log.Clear();
        job.Timing = "";
        job.Indeterminate = true;
        job.Stage = Loc.T("Подготовка");
        job.State = JobState.Running;
        Changed?.Invoke();
        var clock = Stopwatch.StartNew();
        var progress = new Progress<ConversionProgress>(p =>
        {
            if (job.State != JobState.Running) return;
            job.Indeterminate = p.Fraction is null;
            job.Timing = Loc.T("прошло {0}", Time(p.Elapsed)) + (p.Remaining is { } left ? Loc.T(" · осталось около {0}", Time(left)) : "");
            if (p.Fraction is double f) job.Percent = f * 100;
            job.Changed();
            Changed?.Invoke();
        });
        try
        {
            if (job.Task is not null)
            {
                await RunToolAsync(job, cancellation.Token);
                job.Percent = 100;
                job.Indeterminate = false;
                job.Timing = Loc.T("за {0}", Time(clock.Elapsed));
                job.Message = job.Output;
                job.State = JobState.Done;
                return;
            }
            // Имя могли занять, пока задача ждала: подбирается новое, ничего не перезаписывается.
            if (File.Exists(job.Output)) Recalculate(job);
            var plan = job.Plan ?? throw new ConversionException(job.PlanError ?? Loc.T("Настройки некорректны."));
            await Converter.ConvertAsync(FFmpeg!, job.Media!, plan, job.Output, progress, cancellation.Token,
                stage =>
                {
                    job.Indeterminate = stage == ConversionStage.Palette;
                    job.Stage = stage switch
                    {
                        ConversionStage.Palette => Loc.T("Подбор палитры GIF"),
                        ConversionStage.Converting => plan.Reencodes ? Loc.T("Конвертация") : Loc.T("Копирование без перекодирования"),
                        ConversionStage.Verifying => Loc.T("Проверка результата"),
                        _ => Loc.T("Сохранение"),
                    };
                    job.Changed();
                    Changed?.Invoke();
                },
                line => job.Log.AppendLine(line));
            job.Percent = 100;
            job.Indeterminate = false;
            job.Timing = Loc.T("за {0}", Time(clock.Elapsed));
            job.Message = job.Output;
            job.State = JobState.Done;
        }
        catch (OperationCanceledException)
        {
            job.Percent = 0;
            job.State = JobState.Cancelled;
        }
        catch (Exception e)
        {
            Log.Error("Задача не выполнена: " + job.SourcePath, e);
            job.Message = e.Message;
            job.Log.AppendLine(e.Message);
            job.State = JobState.Failed;
        }
        finally
        {
            job.Indeterminate = false;
            _current = null;
            Current = null;
            Changed?.Invoke();
        }
    }

    private async Task RunToolAsync(Job job, CancellationToken token)
    {
        var handler = job.Handler!;
        var tool = _tools.GetValueOrDefault(handler.Tool);
        if (tool?.Found != true)
            throw new ConversionException(Loc.T("{0} не найден. Откройте «Настройки» → «Инструменты».", ExternalTools.Info(handler.Tool).Name));
        job.Stage = Loc.T("Конвертация");
        job.Indeterminate = true; // LibreOffice и Inkscape не сообщают проценты
        job.Percent = 0;
        Changed?.Invoke();
        var progress = new Progress<double>(value =>
        {
            if (job.State != JobState.Running) return;
            job.Indeterminate = false;
            job.Percent = value * 100;
            Changed?.Invoke();
        });
        var task = job.Task!;
        while (true)
        {
            try
            {
                // Копирование и удаление больших файлов не должно выполняться в потоке интерфейса.
                var current = task;
                job.Output = await System.Threading.Tasks.Task.Run(() => handler.RunAsync(tool, current, progress, token), token);
                return;
            }
            catch (PasswordRequiredException e)
            {
                // Пароль живёт только в этой переменной и не сохраняется вместе с задачей.
                var password = AskPassword?.Invoke(job.Name, e.Message);
                if (string.IsNullOrEmpty(password)) throw new OperationCanceledException();
                task = task with { Password = password };
            }
        }
    }

    public static string Time(TimeSpan t) => t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss");
}

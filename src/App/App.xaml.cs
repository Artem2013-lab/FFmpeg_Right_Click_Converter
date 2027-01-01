using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace FFmpegConverter.App;

public partial class App : Application
{
    private const string Title = "FFmpeg Converter";
    private static readonly string Instance = "FFmpegConverter-" + Environment.UserName;
    private Mutex? _mutex;
    private ConversionQueue? _queue;
    private MainWindow? _main;
    private ProgressWindow? _progress;
    private InfoWindow? _info;
    private readonly Queue<string> _gifFiles = new();
    private bool _gifOpen;
    private bool _showingError;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Необработанная ошибка интерфейса", args.Exception);
            args.Handled = true;
            // Повторяющаяся ошибка таймера не должна открывать бесконечную стопку окон.
            if (_showingError) return;
            _showingError = true;
            MessageBox.Show(args.Exception.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
            _showingError = false;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Error("Аварийное завершение", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) => Log.Error("Ошибка фоновой задачи", args.Exception);
        try
        {
            var settings = Settings.Load();
            Loc.SetLanguage(settings.Language);
            Appearance.ApplyTransparency(settings);
            Log.Info($"Запуск {typeof(App).Assembly.GetName().Version?.ToString(3)}, {Environment.OSVersion}");
            if (e.Args is ["--uninstall"])
            {
                Uninstall();
                return;
            }

            // Explorer запускает по одному процессу на файл: все передают файл первой копии.
            for (var attempt = 0; attempt < 30; attempt++)
            {
                _mutex = new Mutex(initiallyOwned: true, @"Local\" + Instance, out var first);
                if (first)
                {
                    _queue = new ConversionQueue();
                    _queue.AddFailed += OnAddFailed;
                    _queue.Finished += Sounds.Finished;
                    _queue.AskPassword = (name, message) =>
                        Dialogs.Password((Window?)_progress ?? _main, name, message);
                    Sounds.Initialize(_queue.Settings);
                    Appearance.Apply(_queue.Settings);
                    _ = ListenAsync();
                    var temporary = settings.TempFolder;
                    _ = Task.Run(() =>
                    {
                        Workspace.Root = temporary;
                        Workspace.RemoveStale(TimeSpan.FromDays(1));
                    });
                    Accept(e.Args);
                    return;
                }
                _mutex.Dispose();
                _mutex = null;
                if (await SendAsync(e.Args)) break;
                if (attempt == 29)
                    MessageBox.Show(Loc.T("Уже запущенная копия не отвечает. Закройте её и повторите."), Title);
            }
            Shutdown();
        }
        catch (Exception error)
        {
            Log.Error("Ошибка запуска", error);
            MessageBox.Show(error.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    /// <summary>Аргументы: [--op идентификатор] файл… Быстрые операции меню не открывают главное окно.</summary>
    private void Accept(string[] args)
    {
        var (operationId, files) = args is ["--op", var id, .. var rest] ? (id, rest) : (null, args);
        if (files.Length > 0 && operationId == FileHandlers.Info.Id)
        {
            ShowInfo(files);
            return;
        }
        if (files.Length > 0 && operationId == "gifsettings")
        {
            foreach (var file in files) _gifFiles.Enqueue(file);
            _ = ShowGifWindowsAsync();
            return;
        }
        var quick = files.Length > 0 && (Presets.Operations.Any(o => o.Id == operationId && !o.OpensSettings)
            || FileHandlers.Operation(operationId) is not null);
        if (quick) ShowProgress();
        else ShowMain();
        _queue!.Add(operationId, files, quick);
    }

    public void ShowInfo(string[] files)
    {
        if (_info is null)
        {
            _info = new InfoWindow(_queue!);
            _info.Closed += (_, _) => _info = null;
            _info.Show();
        }
        _info.Activate();
        _info.Add(files);
    }

    // Окна выбора фрагмента открываются по одному, даже если в Проводнике выбрано много видео.
    private async Task ShowGifWindowsAsync()
    {
        if (_gifOpen) return;
        _gifOpen = true;
        // Пока идёт подготовка, окон ещё нет: приложение не должно завершиться.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            while (_gifFiles.TryDequeue(out var file))
            {
                try
                {
                    await _queue!.ToolsReady;
                    var ffmpeg = _queue.FFmpeg ?? throw new ConversionException(
                        Loc.T("FFmpeg не найден. Установите его (winget install Gyan.FFmpeg) или укажите папку: «Настройки» → «Инструменты»."));
                    var media = await MediaInfo.ProbeAsync(ffmpeg, file);
                    if (media.Kind != MediaKind.Video) throw new ConversionException(Loc.T("Для этого формата нужен видеофайл."));
                    var window = new GifWindow(ffmpeg, media);
                    var closed = new TaskCompletionSource();
                    window.Closed += (_, _) => closed.SetResult();
                    window.Show();
                    window.Activate();
                    await closed.Task;
                    if (window.Result is not { } options) continue;
                    ShowProgress();
                    _queue.AddPrepared(new Job { Media = media, Options = options, Quick = true });
                }
                catch (Exception error)
                {
                    Log.Error("GIF: " + file, error);
                    MessageBox.Show(System.IO.Path.GetFileName(file) + "\n" + error.Message, Title,
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
        finally
        {
            _gifOpen = false;
            ShutdownMode = ShutdownMode.OnLastWindowClose;
            if (!Windows.OfType<Window>().Any(w => w.IsVisible)) Shutdown();
        }
    }

    public void ShowMain()
    {
        if (_main is null)
        {
            _main = new MainWindow(_queue!);
            var window = _main;
            window.Closed += (_, _) => { if (_main == window) _main = null; };
            _main.Show();
        }
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    /// <summary>После смены языка окна создаются заново; очередь и задачи сохраняются.</summary>
    public void Reload(bool openSettings = true)
    {
        var old = _main;
        if (old is null) return;
        _main = null;
        ShowMain();
        var main = _main!;
        old.Close();
        if (openSettings) Dispatcher.BeginInvoke(main.OpenSettings);
    }

    private void ShowProgress()
    {
        if (_progress is null)
        {
            _progress = new ProgressWindow(_queue!);
            _progress.Closed += (_, _) => _progress = null;
            _progress.Show();
        }
        _progress.Activate();
    }

    private void OnAddFailed(string message, bool quick)
    {
        Sounds.Finished(false);
        if (quick)
        {
            ShowProgress();
            _progress!.AddError(message);
        }
        else
        {
            MessageBox.Show(message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Uninstall()
    {
        using var running = new Mutex(false, @"Local\" + Instance, out var notRunning);
        if (!notRunning)
            MessageBox.Show(Loc.T("Сначала закройте окна FFmpeg Converter."), Title);
        else if (MessageBox.Show(Loc.T("Удалить FFmpeg Converter и его пункты контекстного меню?\nВаши файлы не затрагиваются."),
                Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            var settings = MessageBox.Show(Loc.T("Удалить также настройки и пресеты оформления программы?"),
                Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
            Shell.Uninstall(settings);
            MessageBox.Show(Loc.T("Программа удалена."), Title);
            Shell.RemoveFilesAfterExit();
        }
        Shutdown();
    }

    private static async Task<bool> SendAsync(string[] args)
    {
        try
        {
            await using var pipe = new NamedPipeClientStream(".", Instance, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(2000);
            await using var writer = new StreamWriter(pipe);
            await writer.WriteLineAsync(JsonSerializer.Serialize(args));
            return true;
        }
        catch (Exception error) when (error is TimeoutException or IOException)
        {
            return false;
        }
    }

    private async Task ListenAsync()
    {
        while (true)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(Instance, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync();
                using var reader = new StreamReader(pipe);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var line = await reader.ReadLineAsync(timeout.Token);
                if (line is not null && JsonSerializer.Deserialize<string[]>(line) is { } args)
                {
                    // Ошибка обработки одного запроса не должна останавливать приём следующих.
                    try { Accept(args); }
                    catch (Exception error)
                    {
                        Log.Error("Не удалось обработать запрос из Проводника", error);
                        MessageBox.Show(error.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
            catch (Exception error) when (error is IOException or JsonException or OperationCanceledException)
            {
                Log.Error("Повреждённое сообщение от второй копии", error);
                await Task.Delay(100); // повреждённое сообщение не должно останавливать приём следующих
            }
        }
    }

    /// <summary>
    /// Общая защита при закрытии окна: если оно последнее и идёт конвертация — спросить,
    /// дождаться остановки FFmpeg и только потом закрыться.
    /// </summary>
    public static bool BlocksClose(Window window, ConversionQueue queue)
    {
        var another = Current.Windows.OfType<Window>().Any(w => w != window && w.IsVisible && w is global::FFmpegConverter.App.MainWindow or ProgressWindow);
        if (another || !queue.IsRunning) return false;
        if (MessageBox.Show(window, Loc.T("Идёт конвертация. Отменить её и закрыть?"), Title,
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            _ = StopAndCloseAsync(window, queue);
        return true;
    }

    private static async Task StopAndCloseAsync(Window window, ConversionQueue queue)
    {
        await queue.StopAsync();
        await window.Dispatcher.InvokeAsync(window.Close, DispatcherPriority.Background);
    }
}

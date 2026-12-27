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

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        try
        {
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
                    _ = ListenAsync();
                    Accept(e.Args);
                    return;
                }
                _mutex.Dispose();
                _mutex = null;
                if (await SendAsync(e.Args)) break;
                if (attempt == 29)
                    MessageBox.Show("Уже запущенная копия не отвечает. Закройте её и повторите.", Title);
            }
            Shutdown();
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    /// <summary>Аргументы: [--op идентификатор] файл… Быстрые операции меню не открывают главное окно.</summary>
    private void Accept(string[] args)
    {
        var (operationId, files) = args is ["--op", var id, .. var rest] ? (id, rest) : (null, args);
        var quick = Presets.Operations.Any(o => o.Id == operationId && !o.OpensSettings) && files.Length > 0;
        if (quick) ShowProgress();
        else ShowMain();
        _queue!.Add(operationId, files, quick);
    }

    public void ShowMain()
    {
        if (_main is null)
        {
            _main = new MainWindow(_queue!);
            _main.Closed += (_, _) => _main = null;
            _main.Show();
        }
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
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
            MessageBox.Show("Сначала закройте окна FFmpeg Converter.", Title);
        else if (MessageBox.Show("Удалить FFmpeg Converter и его пункты контекстного меню?\nВаши файлы не затрагиваются.",
                Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            Shell.Uninstall();
            MessageBox.Show("Программа удалена.", Title);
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
                    Accept(args);
            }
            catch (Exception error) when (error is IOException or JsonException or OperationCanceledException)
            {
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
        if (MessageBox.Show(window, "Идёт конвертация. Отменить её и закрыть?", Title,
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

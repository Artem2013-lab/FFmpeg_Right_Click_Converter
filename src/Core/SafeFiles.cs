using System.Diagnostics;

namespace FFmpegConverter;

/// <summary>Общие правила для внешних инструментов: ничего не перезаписывать и убирать за собой.</summary>
public static class SafeFiles
{
    /// <summary>Свободное имя файла или папки в указанной папке: «имя», «имя (2)», …</summary>
    public static string Unique(string folder, string stem, string extension, IEnumerable<string>? reserved = null)
    {
        var taken = reserved?.ToList() ?? [];
        for (var i = 1; ; i++)
        {
            var path = Path.Combine(folder, $"{stem}{(i == 1 ? "" : $" ({i})")}{extension}");
            if (!File.Exists(path) && !Directory.Exists(path) && !taken.Any(t => OutputPath.Same(t, path))) return path;
        }
    }

    /// <summary>Имя результата из имени исходника; непригодное для Windows заменяется запасным.</summary>
    public static string Stem(string name, string fallback)
    {
        name = name.Trim().TrimEnd('.', ' ');
        if (name.Length > 170) name = name[..(char.IsHighSurrogate(name[169]) ? 169 : 170)].TrimEnd('.', ' ');
        try { OutputPath.ValidateName(name); return name; }
        catch (ConversionException) { return fallback; }
    }

    /// <summary>Переносит готовый файл под свободное имя. Копия на другом диске сначала пишется во временный файл.</summary>
    public static string Publish(string source, string folder, string stem, string extension)
    {
        var partial = Path.Combine(folder, $"~ffc-{Guid.NewGuid():N}.partial{extension}");
        try
        {
            File.Move(source, partial);
            while (true)
            {
                var target = Unique(folder, stem, extension);
                try { File.Move(partial, target, overwrite: false); return target; }
                catch (IOException) when (File.Exists(target)) { } // имя заняли между проверкой и переносом
            }
        }
        finally { TryDelete(partial); }
    }

    /// <summary>Папка результата: указанная пользователем (только полный путь) или папка исходника.</summary>
    public static string Folder(string? chosen, string input)
    {
        if (!string.IsNullOrWhiteSpace(chosen) && !Path.IsPathFullyQualified(chosen))
            throw new ConversionException(Loc.T("Укажите полный путь к папке, например C:\\Видео."));
        var folder = Path.GetFullPath(string.IsNullOrWhiteSpace(chosen)
            ? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(input))) ?? Path.GetPathRoot(Path.GetFullPath(input))!
            : chosen);
        if (!Directory.Exists(folder)) throw new ConversionException(Loc.T("Папка не найдена: ") + folder);
        return folder;
    }

    public static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            else if (Directory.Exists(path))
            {
                // Содержимое архива могло быть «только для чтения».
                var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
                foreach (var file in Directory.EnumerateFiles(path, "*", options)) File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Антивирус может держать файл: ошибка очистки не должна скрывать настоящую причину сбоя.
        }
    }

    /// <summary>Запуск инструмента с прогрессом, отменой и ограничением по времени. Аргументы передаются списком.</summary>
    public static async Task<(int ExitCode, string Output, string Error)> RunAsync(string file, IEnumerable<string> arguments,
        CancellationToken token, TimeSpan? timeout = null, Action<double>? percent = null, string? workingDirectory = null)
    {
        token.ThrowIfCancellationRequested();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        if (timeout is { } t) limit.CancelAfter(t);
        var list = arguments.ToList();
        var start = FFmpeg.StartInfo(file, list);
        if (workingDirectory is not null) start.WorkingDirectory = workingDirectory;
        Log.Info("Запуск: " + Log.Command(file, list));
        using var process = Process.Start(start)
            ?? throw new ConversionException(Loc.T("Не удалось запустить {0}", file));
        ChildProcessJob.Attach(process);
        process.StandardInput.Close();
        var error = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var output = new System.Text.StringBuilder();
        async Task ReadOutput()
        {
            var buffer = new char[1024];
            var number = 0;
            int count;
            while ((count = await process.StandardOutput.ReadAsync(buffer.AsMemory(), CancellationToken.None)) > 0)
            {
                lock (output) output.Append(buffer, 0, count);
                if (percent is null) continue;
                // 7-Zip обновляет проценты без перевода строки.
                foreach (var c in buffer.AsSpan(0, count))
                {
                    if (char.IsAsciiDigit(c)) number = Math.Min(1000, number * 10 + (c - '0'));
                    else
                    {
                        if (c == '%' && number <= 100) percent(number / 100.0);
                        number = 0;
                    }
                }
            }
        }
        try
        {
            // В Windows начатое чтение канала не отменяется: ждать надо так, чтобы отмена и
            // ограничение времени срабатывали, даже пока чтение заблокировано.
            var reading = Task.Run(ReadOutput, CancellationToken.None);
            await process.WaitForExitAsync(limit.Token);
            var errors = "";
            try
            {
                // Дочерний процесс инструмента может держать канал открытым после его завершения.
                await Task.WhenAll(reading, error).WaitAsync(TimeSpan.FromSeconds(10), limit.Token);
                errors = await error;
            }
            catch (TimeoutException)
            {
                Log.Error($"{Path.GetFileName(file)}: программа завершилась, но не закрыла вывод");
                if (error.IsCompletedSuccessfully) errors = error.Result;
            }
            if (process.ExitCode != 0) Log.Error($"{Path.GetFileName(file)}: код {process.ExitCode}. {errors.Trim()}");
            lock (output) return (process.ExitCode, output.ToString(), errors);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try { await process.WaitForExitAsync(stop.Token); }
            catch (OperationCanceledException) { Log.Error(Path.GetFileName(file) + ": процесс не остановился"); }
            if (!token.IsCancellationRequested)
                throw new ConversionException(Loc.T("Инструмент не ответил вовремя и был остановлен."));
            throw;
        }
    }
}

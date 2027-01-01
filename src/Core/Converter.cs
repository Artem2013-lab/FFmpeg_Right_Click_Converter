using System.Diagnostics;
using System.Globalization;

namespace FFmpegConverter;

/// <summary>Fraction и Remaining равны null, если их нельзя определить достоверно.</summary>
public sealed record ConversionProgress(double? Fraction, TimeSpan Elapsed, TimeSpan? Remaining);

public enum ConversionStage { Palette, Converting, Verifying, Saving }

public static class OutputPath
{
    private static readonly char[] Forbidden = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    public static bool Same(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    public static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Forbidden) >= 0 || name.Any(char.IsControl)
            || name.EndsWith('.') || name.EndsWith(' ') || name.Length > 200)
            throw new ConversionException(Loc.T("Недопустимое имя файла. Нельзя использовать < > : \" / \\ | ? *"));
        var stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && stem[..3] is "COM" or "LPT" && char.IsDigit(stem[3])))
            throw new ConversionException(Loc.T("Это имя зарезервировано Windows."));
    }

    /// <summary>Свободный путь: не занят на диске, не совпадает с исходником и с другими задачами.</summary>
    public static string Suggest(string input, string? folder, string? name, string extension, IEnumerable<string> reserved)
    {
        // Относительный путь зависел бы от того, откуда запущена программа (из Проводника это System32).
        if (!string.IsNullOrWhiteSpace(folder) && !Path.IsPathFullyQualified(folder))
            throw new ConversionException(Loc.T("Укажите полный путь к папке, например C:\\Видео."));
        folder = Path.GetFullPath(string.IsNullOrWhiteSpace(folder) ? Path.GetDirectoryName(Path.GetFullPath(input))! : folder);
        if (string.IsNullOrWhiteSpace(name))
        {
            var stem = Path.GetFileNameWithoutExtension(input);
            if (stem.Length > 170) stem = stem[..(char.IsHighSurrogate(stem[169]) ? 169 : 170)];
            name = stem + "_converted";
        }
        ValidateName(name);
        var taken = reserved.ToList();
        for (var i = 1; ; i++)
        {
            var path = Path.Combine(folder, $"{name}{(i == 1 ? "" : $" ({i})")}.{extension}");
            if (!File.Exists(path) && !Directory.Exists(path) && !Same(path, input) && !taken.Any(t => Same(t, path)))
                return path;
        }
    }
}

public static class Converter
{
    /// <summary>Грубая оценка размера результата в байтах.</summary>
    public static long EstimateSize(MediaInfo media, ConversionOptions options)
    {
        if (options.Format is "gif" && media.Kind == MediaKind.Video)
            return Gif.EstimateBytes(media, options);
        if (options.Format is "wav" && media.Audio.FirstOrDefault() is { } a)
            return (long)(media.Duration * a.SampleRate * Math.Max(1, a.Channels) * 3);
        if (options.Format is "bmp" or "tiff" or "png" && media.Video.FirstOrDefault() is { } v)
            return (long)v.Width * v.Height * 4;
        if (options.VideoBitrateK is int kbps)
            return (long)(media.Duration * (kbps + (options.AudioBitrateK ?? 192)) * 125);
        return media.Size;
    }

    public static long? FreeSpace(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\")) return null; // сетевой путь
            return new DriveInfo(OperatingSystem.IsWindows() ? root : Path.GetDirectoryName(Path.GetFullPath(path))!).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null; // место узнать нельзя — FFmpeg сам сообщит, если оно закончится
        }
    }

    public static async Task ConvertAsync(FFmpeg ffmpeg, MediaInfo media, ConversionPlan plan, string output,
        IProgress<ConversionProgress>? progress, CancellationToken token,
        Action<ConversionStage>? stage = null, Action<string>? log = null)
    {
        output = Path.GetFullPath(output);
        if (OutputPath.Same(output, media.Path)) throw new ConversionException(Loc.T("Результат совпадает с исходным файлом."));
        if (File.Exists(output)) throw new ConversionException(Loc.T("Файл уже существует: ") + output);
        var folder = Path.GetDirectoryName(output)!;
        if (!Directory.Exists(folder)) throw new ConversionException(Loc.T("Папка не найдена: ") + folder);
        if (FreeSpace(output) is long free && free < 100L * 1024 * 1024)
            throw new ConversionException(Loc.T("На диске меньше 100 МБ свободного места."));

        // FFmpeg пишет только в этот временный файл; удалять при отмене можно лишь его.
        var temporary = Path.Combine(folder, $"~ffc-{Guid.NewGuid():N}.partial{Path.GetExtension(output)}");
        var palette = plan.PaletteFilter is null ? null
            : Path.Combine(folder, $"~ffc-{Guid.NewGuid():N}.partial.png");
        string[] common = ["-hide_banner", "-nostdin", "-v", "error", "-nostats", "-progress", "pipe:1", "-n"];
        List<string> Input() => [.. common, .. plan.InputOptions, .. MediaInfo.InputArguments(media.Path)];

        var arguments = Input();
        if (palette is not null) arguments.AddRange(["-protocol_whitelist", "file", "-i", palette]);
        arguments.AddRange(plan.Arguments);
        arguments.AddRange(["-f", plan.Format.Muxer, temporary]);
        var duration = media.Kind == MediaKind.Image ? 0 : plan.Duration ?? media.Duration;

        // Только для показа пользователю: процесс получает аргументы списком, а не этой строкой.
        void Log(List<string> list) =>
            log?.Invoke("ffmpeg " + string.Join(' ', list.Select(a => a.Contains(' ') ? $"\"{a}\"" : a)));
        FFmpegConverter.Log.Info("Конвертация: " + FFmpegConverter.Log.Command(ffmpeg.FfmpegPath, arguments));
        try
        {
            if (palette is not null)
            {
                var first = Input();
                first.AddRange(["-map", "0:V:0", "-vf", plan.PaletteFilter!, "-frames:v", "1", "-update", "1", "-f", "image2", palette]);
                Log(first);
                stage?.Invoke(ConversionStage.Palette);
                await RunAsync(ffmpeg, first, 0, null, log, token);
            }
            Log(arguments);
            stage?.Invoke(ConversionStage.Converting);
            await RunAsync(ffmpeg, arguments, duration, progress, log, token);
            stage?.Invoke(ConversionStage.Verifying);
            await VerifyAsync(ffmpeg, media, plan, temporary, token);
            token.ThrowIfCancellationRequested();
            stage?.Invoke(ConversionStage.Saving);
            File.Move(temporary, output, overwrite: false);
        }
        finally
        {
            await DeleteTemporaryAsync(temporary);
            if (palette is not null) await DeleteTemporaryAsync(palette);
        }
    }

    private static async Task RunAsync(FFmpeg ffmpeg, List<string> arguments, double duration,
        IProgress<ConversionProgress>? progress, Action<string>? log, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(FFmpeg.StartInfo(ffmpeg.FfmpegPath, arguments))
            ?? throw new ConversionException(Loc.T("Не удалось запустить FFmpeg."));
        ChildProcessJob.Attach(process);
        process.StandardInput.Close();
        var errors = new Queue<string>();
        var errorTask = Task.Run(async () =>
        {
            while (await process.StandardError.ReadLineAsync() is { } line)
            {
                errors.Enqueue(line);
                if (errors.Count > 15) errors.Dequeue();
            }
        });
        var clock = Stopwatch.StartNew();
        try
        {
            while (await process.StandardOutput.ReadLineAsync(token) is { } line)
            {
                if (!line.StartsWith("out_time_us=")) continue;
                double? fraction = null;
                TimeSpan? remaining = null;
                if (duration > 0 && long.TryParse(line.AsSpan(12), CultureInfo.InvariantCulture, out var us) && us > 0)
                {
                    fraction = Math.Clamp(us / 1e6 / duration, 0, 1);
                    if (fraction > 0.03 && clock.Elapsed.TotalSeconds > 3)
                        remaining = clock.Elapsed * ((1 - fraction.Value) / fraction.Value);
                }
                progress?.Report(new ConversionProgress(fraction, clock.Elapsed, remaining));
            }
            await process.WaitForExitAsync(token);
            await errorTask;
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            await errorTask;
            throw;
        }
        foreach (var line in errors) log?.Invoke(line);
        if (process.ExitCode != 0)
            FFmpegConverter.Log.Error($"ffmpeg: код {process.ExitCode}. " + string.Join(" | ", errors));
        if (process.ExitCode != 0)
            throw new ConversionException(Loc.T("FFmpeg завершился с ошибкой:\n") + string.Join('\n', errors));
    }

    private static async Task VerifyAsync(FFmpeg ffmpeg, MediaInfo source, ConversionPlan plan, string file, CancellationToken token)
    {
        if (!File.Exists(file) || new FileInfo(file).Length == 0)
            throw new ConversionException(Loc.T("FFmpeg не создал результат."));
        // FFprobe не во всех версиях читает анимированный WebP, поэтому проверяем только сигнатуру.
        if (plan.Format.Id == "webp")
        {
            var header = new byte[12];
            await using var stream = File.OpenRead(file);
            await stream.ReadExactlyAsync(header, token);
            if (System.Text.Encoding.ASCII.GetString(header, 8, 4) != "WEBP")
                throw new ConversionException(Loc.T("Проверка результата не пройдена: это не WebP."));
            return;
        }
        var result = await MediaInfo.ProbeAsync(ffmpeg, file, token);
        if (plan.HasVideo && !result.Video.Any()) throw new ConversionException(Loc.T("Проверка: в результате нет видео."));
        if (plan.HasAudio && !result.Audio.Any()) throw new ConversionException(Loc.T("Проверка: в результате нет звука."));
        // Raw ADTS AAC не хранит точную длительность.
        var expected = plan.Duration ?? source.Duration;
        if (source.Kind != MediaKind.Image && plan.Format.Id != "aac" && expected > 0 && result.Duration > 0
            && result.Duration < expected - Math.Max(2, expected * 0.03))
            throw new ConversionException(
                Loc.T("Проверка: результат короче исходника ({0:F0} с вместо {1:F0} с).", result.Duration, expected));
    }

    private static async Task DeleteTemporaryAsync(string path)
    {
        for (var attempt = 0; File.Exists(path); attempt++)
        {
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Антивирус может держать файл. Ошибка очистки не должна скрывать причину сбоя конвертации.
                if (attempt >= 10) return;
                await Task.Delay(200);
            }
        }
    }
}

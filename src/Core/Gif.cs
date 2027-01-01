using System.Globalization;

namespace FFmpegConverter;

/// <summary>Создание GIF из видео: фрагмент, фильтры, оценка размера и предпросмотр.</summary>
public static class Gif
{
    public const int DefaultFps = 12;
    public const int DefaultWidth = 480;
    /// <summary>Пороги только для предупреждения: длина GIF не ограничивается.</summary>
    public const double LongSeconds = 20;
    public const long LargeBytes = 25L * 1024 * 1024;

    /// <summary>Выбранный фрагмент в секундах. Length = null, если длительность видео неизвестна.</summary>
    public static (double Start, double? Length) Fragment(MediaInfo media, ConversionOptions o)
    {
        var start = o.Start ?? 0;
        var total = media.Duration > 0 ? media.Duration : (double?)null;
        if (start < 0 || o.End is <= 0 || o.End <= start || total is not null && start >= total)
            throw new ConversionException(Loc.T("Начало и конец фрагмента заданы неверно."));
        var end = o.End is double e && total is double t ? Math.Min(e, t) : o.End ?? total;
        return (start, end - start);
    }

    /// <summary>Очень грубая оценка: настоящий размер сильно зависит от содержимого.</summary>
    public static long EstimateBytes(MediaInfo media, ConversionOptions o)
    {
        var video = media.Video.First();
        var width = Math.Min(o.Width ?? DefaultWidth, video.Width);
        var height = video.Width > 0 ? (double)width * video.Height / video.Width : width;
        var bytesPerPixel = o.Quality switch
        {
            Quality.Maximum => 0.35, Quality.Balanced => 0.2, Quality.Small => 0.14, _ => 0.28,
        };
        var frames = (Fragment(media, o).Length ?? 0) * (o.Fps ?? DefaultFps);
        return (long)(width * height * frames * bytesPerPixel);
    }

    private static string Scale(ConversionOptions o) => string.Create(CultureInfo.InvariantCulture,
        $"fps={o.Fps ?? DefaultFps},scale='min({o.Width ?? DefaultWidth},iw)':-1:flags=lanczos");

    public static ConversionPlan Plan(MediaInfo media, ConversionOptions o, FFmpeg ffmpeg)
    {
        if (media.Kind != MediaKind.Video) throw new ConversionException(Loc.T("Для этого формата нужен видеофайл."));
        if (!ffmpeg.Encoders.Contains("gif")) throw new ConversionException(Loc.T("В вашей сборке FFmpeg нет кодировщика GIF."));
        if (o.Width is < 16 or > 8640 || o.Fps is > 50)
            throw new ConversionException(Loc.T("Для GIF ширина должна быть от 16 до 8640, а частота — не больше 50 кадр/с."));
        var (start, length) = Fragment(media, o);

        var (colors, dither) = o.Quality switch
        {
            Quality.Maximum => (256, "sierra2_4a"),
            Quality.Balanced => (128, "bayer:bayer_scale=3"),
            Quality.Small => (64, "bayer:bayer_scale=5"),
            _ => (256, "bayer:bayer_scale=2"),
        };
        var statistics = o.Quality == Quality.Maximum ? "full" : "diff";

        var input = new List<string>();
        if (start > 0) input.AddRange(["-ss", start.ToString("0.###", CultureInfo.InvariantCulture)]);
        if (o.End is not null && length is double l) input.AddRange(["-t", l.ToString("0.###", CultureInfo.InvariantCulture)]);

        var warnings = new List<string>();
        if (length is null || length > LongSeconds)
            warnings.Add(Loc.T("Фрагмент длинный: GIF будет создаваться долго и получится большим. Укажите начало и конец."));
        var estimate = EstimateBytes(media, o);
        if (estimate > LargeBytes)
            warnings.Add(Loc.T("Ожидаемый размер GIF большой (грубо около {0} МБ). Сократите фрагмент, ширину или частоту кадров.", estimate >> 20));

        // Палитра считается отдельным первым проходом: иначе FFmpeg держал бы все кадры в памяти.
        return new ConversionPlan(
            ["-filter_complex", $"[0:V:0]{Scale(o)}[v];[v][1:v]paletteuse=dither={dither}[out]", "-map", "[out]", "-loop", "0"],
            warnings, Reencodes: true)
        {
            HasVideo = true,
            InputOptions = input,
            PaletteFilter = $"{Scale(o)},palettegen=max_colors={colors}:stats_mode={statistics}",
            Duration = length,
        };
    }

    /// <summary>Один кадр PNG в указанный момент; null, если в этом месте кадра нет.</summary>
    public static async Task<byte[]?> FrameAsync(FFmpeg ffmpeg, MediaInfo media, double seconds, CancellationToken token)
    {
        var folder = Workspace.Create("svg");
        try
        {
            var output = Path.Combine(folder.FullName, "frame.png");
            List<string> arguments = ["-hide_banner", "-nostdin", "-v", "error", "-ss",
                Math.Max(0, seconds).ToString("0.###", CultureInfo.InvariantCulture), .. MediaInfo.InputArguments(media.Path),
                "-map", "0:V:0", "-frames:v", "1", "-vf", "scale='min(320,iw)':-2", "-update", "1", "-f", "image2",
                output];
            var result = await FFmpeg.RunAsync(ffmpeg.FfmpegPath, arguments, token);
            if (result.ExitCode != 0) throw new ConversionException(Loc.T("FFmpeg завершился с ошибкой:\n") + result.Error.Trim());
            return File.Exists(output) ? await File.ReadAllBytesAsync(output, token) : null;
        }
        finally { SafeFiles.TryDelete(folder.FullName); }
    }

    /// <summary>Оценка по пробному GIF из середины фрагмента (до 3 секунд).</summary>
    public static async Task<long> MeasureAsync(FFmpeg ffmpeg, MediaInfo media, ConversionOptions o, CancellationToken token)
    {
        var (start, length) = Fragment(media, o);
        var total = length ?? 3;
        var sample = Math.Min(3, total);
        var middle = start + (total - sample) / 2;
        return await RenderAsync(ffmpeg, media, o with { Start = middle, End = middle + sample },
            (file, _) => Task.FromResult((long)(new FileInfo(file).Length * (total / sample))), token);
    }

    /// <summary>
    /// Первые секунды фрагмента в виде кадров PNG. Кадры извлекает сам FFmpeg:
    /// так окну не нужен декодер анимированных GIF.
    /// </summary>
    public static Task<IReadOnlyList<byte[]>> PreviewAsync(
        FFmpeg ffmpeg, MediaInfo media, ConversionOptions o, CancellationToken token)
    {
        var (start, length) = Fragment(media, o);
        var small = o with { Start = start, End = start + Math.Min(3, length ?? 3), Width = Math.Min(o.Width ?? DefaultWidth, 360) };
        return RenderAsync<IReadOnlyList<byte[]>>(ffmpeg, media, small, async (file, folder) =>
        {
            // «%» в пути временной папки не должен считаться частью шаблона имён кадров.
            var pattern = Path.Combine(folder.Replace("%", "%%"), "frame%04d.png");
            var result = await FFmpeg.RunAsync(ffmpeg.FfmpegPath,
                ["-hide_banner", "-nostdin", "-v", "error", "-protocol_whitelist", "file", "-i", file, "-f", "image2", pattern], token);
            if (result.ExitCode != 0) throw new ConversionException(Loc.T("FFmpeg завершился с ошибкой:\n") + result.Error.Trim());
            var frames = new List<byte[]>();
            foreach (var frame in Directory.GetFiles(folder, "frame*.png").Order(StringComparer.Ordinal))
                frames.Add(await File.ReadAllBytesAsync(frame, token));
            return frames;
        }, token);
    }

    /// <summary>Создаёт пробный GIF во временной папке, читает из неё нужное и удаляет папку.</summary>
    private static async Task<T> RenderAsync<T>(FFmpeg ffmpeg, MediaInfo media, ConversionOptions o,
        Func<string, string, Task<T>> read, CancellationToken token)
    {
        var folder = Workspace.Create("svg"); // пробные файлы; имя из списка очищаемых
        try
        {
            var plan = Plan(media, o with { Format = "gif" }, ffmpeg) with { Format = Presets.Get("gif") };
            var output = Path.Combine(folder.FullName, "sample.gif");
            await Converter.ConvertAsync(ffmpeg, media, plan, output, null, token);
            return await read(output, folder.FullName);
        }
        finally
        {
            try { folder.Delete(recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // уберёт очистка диска
        }
    }
}

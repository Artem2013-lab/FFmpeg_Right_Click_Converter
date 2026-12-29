using System.Globalization;

namespace FFmpegConverter;

/// <summary>Arguments — всё между входным и выходным файлом; Warnings — возможные потери данных.</summary>
public sealed record ConversionPlan(IReadOnlyList<string> Arguments, IReadOnlyList<string> Warnings, bool Reencodes)
{
    public OutputFormat Format { get; init; } = null!;
    public bool HasVideo { get; init; }
    public bool HasAudio { get; init; }
    /// <summary>Параметры перед -i (начало и длина фрагмента, размер SVG).</summary>
    public IReadOnlyList<string> InputOptions { get; init; } = [];
    /// <summary>Если задан, сначала строится палитра GIF, а она передаётся вторым входом.</summary>
    public string? PaletteFilter { get; init; }
    /// <summary>Ожидаемая длительность результата, если она отличается от исходной.</summary>
    public double? Duration { get; init; }
}

public static class ArgumentBuilder
{
    private static readonly string[] LosslessEncoders = ["flac", "alac", "pcm_s16le", "pcm_s24le", "png", "bmp", "tiff"];
    private static readonly string[] TextSubtitles = ["subrip", "ass", "ssa", "webvtt", "mov_text", "text"];

    public static ConversionPlan Build(MediaInfo media, ConversionOptions options, FFmpeg ffmpeg)
    {
        var format = Presets.Get(options.Format);
        if (!Presets.IsAvailable(format, ffmpeg))
            throw new ConversionException(Loc.T("Ваша сборка FFmpeg не умеет создавать {0}.", format.Title));
        var maximumCrf = options.Format == "webp" ? 100 : 63; // у WebP это качество 0–100
        if (options.Height is < 16 or > 8640 || options.Fps is < 1 or > 240 || options.Crf < 0 || options.Crf > maximumCrf
            || options.VideoBitrateK is < 50 or > 500_000 || options.AudioBitrateK is < 8 or > 3000)
            throw new ConversionException(Loc.T("Одно из числовых значений вне допустимых пределов."));

        var plan = format.Kind switch
        {
            _ when format.Id == "gif" && media.Kind == MediaKind.Video => Gif.Plan(media, options, ffmpeg),
            MediaKind.Image => BuildImage(media, format, options, ffmpeg),
            MediaKind.Audio => BuildAudio(media, format, options, ffmpeg),
            _ => BuildVideo(media, format, options, ffmpeg),
        };
        return plan with { Format = format };
    }

    private static ConversionPlan BuildVideo(MediaInfo media, OutputFormat format, ConversionOptions o, FFmpeg ffmpeg)
    {
        if (media.Kind != MediaKind.Video) throw new ConversionException(Loc.T("Для этого формата нужен видеофайл."));
        var video = media.Video.First();
        var args = new List<string> { "-map", "0:V:0", "-map", "0:a?", "-map_metadata", "0" };
        var warnings = new List<string>();
        var reencodes = false;

        var profile = o.Profile is null ? null : Presets.GetProfile(o.Profile);
        if (profile is not null && profile.Format != format.Id)
            throw new ConversionException(Loc.T("Профиль «{0}» создаёт только {1}.", Loc.T(profile.Title), Presets.Get(profile.Format).Title));

        var changesPicture = o.Height is not null || o.Fps is not null;
        var encoder = profile?.VideoEncoder ?? o.VideoCodec;
        if (encoder is null)
            encoder = !changesPicture && o.VideoBitrateK is null && o.Crf is null && CanCopy(format.CopyVideo, video.Codec)
                ? "copy" : Presets.FirstAvailable(format.VideoEncoders, ffmpeg);
        if (encoder == "copy")
        {
            if (changesPicture) throw new ConversionException(Loc.T("Нельзя изменить разрешение или частоту кадров при копировании видео."));
            if (!CanCopy(format.CopyVideo, video.Codec))
                throw new ConversionException(Loc.T("Кодек {0} нельзя скопировать в {1}.", video.Codec, format.Title));
            args.AddRange(["-c:v", "copy"]);
        }
        else
        {
            Require(format.VideoEncoders, encoder, format, ffmpeg);
            reencodes = true;
            args.AddRange(["-c:v", encoder]);
            args.AddRange(VideoQuality(encoder, o));

            var filters = new List<string>();
            var needsEven = encoder.Contains("264") || encoder.Contains("265") || encoder.Contains("hevc")
                || encoder.Contains("av1") || encoder.Contains("vp9") || encoder == "mpeg4";
            if (profile is not null)
            {
                var portrait = video.Height > video.Width;
                var (w, h) = portrait ? (profile.ShortSide, profile.LongSide) : (profile.LongSide, profile.ShortSide);
                // Только уменьшение, с сохранением пропорций и чётными сторонами.
                filters.Add($"scale=w='min({w},iw)':h='min({h},ih)':force_original_aspect_ratio=decrease:force_divisible_by=2");
                if (video.Fps > profile.MaxFps + 0.01) filters.Add($"fps={profile.MaxFps}");
                args.AddRange(profile.VideoArguments);
            }
            else if (o.Height is int height)
            {
                if (height > video.Height) warnings.Add(Loc.T("Увеличение разрешения не добавит деталей, но увеличит файл."));
                filters.Add($"scale=-2:{height - height % 2}");
            }
            else if (needsEven && (video.Width % 2 != 0 || video.Height % 2 != 0))
                filters.Add("scale=trunc(iw/2)*2:trunc(ih/2)*2");
            if (o.Fps is int fps) filters.Add($"fps={fps}");
            if (filters.Count > 0) args.AddRange(["-vf", string.Join(',', filters)]);

            // yuv420p воспроизводится почти везде; о понижении качества цвета сообщаем.
            if (needsEven)
            {
                args.AddRange(["-pix_fmt", "yuv420p"]);
                if (video.PixelFormat is not ("yuv420p" or "yuvj420p" or "nv12" or ""))
                    warnings.Add(Loc.T("Цвет {0} будет преобразован в 8 бит 4:2:0.", video.PixelFormat));
            }
            if (video.ColorTransfer is "smpte2084" or "arib-std-b67")
                warnings.Add(Loc.T("Исходное видео в HDR: после перекодирования цвета могут исказиться."));
        }
        var isMovie = format.Id is "mp4" or "mov";
        if (isMovie && (encoder is "libx265" || encoder.StartsWith("hevc_") || (encoder == "copy" && video.Codec == "hevc")))
            args.AddRange(["-tag:v", "hvc1"]);

        if (media.Audio.Any())
        {
            var audio = profile is null ? o : o with { AudioCodec = profile.AudioEncoder };
            reencodes |= AddAudio(args, media, format, audio, ffmpeg, warnings);
            if (profile is not null)
            {
                args.AddRange(["-ac", "2", "-ar", "48000"]);
                if (media.Audio.Any(a => a.Channels > 2)) warnings.Add(Loc.T("Многоканальный звук будет сведён в стерео."));
            }
        }
        if (media.Video.Count() > 1) warnings.Add(Loc.T("Будет сохранена только первая видеодорожка."));
        AddSubtitles(args, media, format, warnings);
        if (isMovie) args.AddRange(["-movflags", "+faststart"]);

        return new ConversionPlan(args, warnings, reencodes) { HasVideo = true, HasAudio = media.Audio.Any() };
    }

    private static ConversionPlan BuildAudio(MediaInfo media, OutputFormat format, ConversionOptions o, FFmpeg ffmpeg)
    {
        if (!media.Audio.Any()) throw new ConversionException(Loc.T("В файле нет звуковой дорожки."));
        var args = new List<string> { "-map", "0:a:0", "-map_metadata", "0", "-vn" };
        var warnings = new List<string>();
        if (media.Audio.Count() > 1) warnings.Add(Loc.T("Будет сохранена только первая звуковая дорожка."));
        var reencodes = AddAudio(args, media, format, o, ffmpeg, warnings, firstOnly: true);
        return new ConversionPlan(args, warnings, reencodes) { HasAudio = true };
    }

    /// <returns>true, если звук перекодируется с потерями.</returns>
    private static bool AddAudio(List<string> args, MediaInfo media, OutputFormat format, ConversionOptions o,
        FFmpeg ffmpeg, List<string> warnings, bool firstOnly = false)
    {
        var sources = firstOnly ? media.Audio.Take(1).ToList() : media.Audio.ToList();
        var canCopy = sources.All(a => CanCopy(format.CopyAudio, a.Codec));
        var encoder = o.AudioCodec ?? (canCopy && o.AudioBitrateK is null && o.Quality != Quality.Small
            ? "copy" : Presets.FirstAvailable(format.AudioEncoders, ffmpeg));
        if (encoder == "copy")
        {
            if (!canCopy) throw new ConversionException(Loc.T("Звук {0} нельзя скопировать в {1}.", sources[0].Codec, format.Title));
            args.AddRange(["-c:a", "copy"]);
            return false;
        }

        Require(format.AudioEncoders, encoder, format, ffmpeg);
        args.AddRange(["-c:a", encoder]);
        var lossless = LosslessEncoders.Contains(encoder);
        if (!lossless)
        {
            if (o.AudioBitrateK is int kbps) args.AddRange(["-b:a", $"{kbps}k"]);
            else
            {
                var q = o.Quality == Quality.Custom ? Quality.High : o.Quality;
                args.AddRange(encoder switch
                {
                    "libmp3lame" => ["-q:a", Pick(q, "0", "2", "4", "6")],
                    "libvorbis" => ["-q:a", Pick(q, "8", "6", "5", "2")],
                    "libopus" => ["-b:a", Pick(q, "192k", "160k", "128k", "64k")],
                    "ac3" => ["-b:a", Pick(q, "448k", "384k", "256k", "192k")],
                    _ => new[] { "-b:a", Pick(q, "256k", "192k", "160k", "96k") },
                });
            }
        }
        if (encoder == "pcm_s16le" && sources.Any(a => a.Codec is "pcm_s24le" or "pcm_s32le"))
            warnings.Add(Loc.T("Разрядность звука будет понижена до 16 бит."));
        if (encoder == "libmp3lame" && sources.Any(a => a.Channels > 2))
            warnings.Add(Loc.T("Многоканальный звук будет сведён в стерео."));
        return !lossless;
    }

    private static void AddSubtitles(List<string> args, MediaInfo media, OutputFormat format, List<string> warnings)
    {
        var index = 0;
        var dropped = 0;
        foreach (var subtitle in media.Subtitles)
        {
            var text = TextSubtitles.Contains(subtitle.Codec);
            var codec = format.Id switch
            {
                "mkv" => subtitle.Codec == "mov_text" ? "srt" : "copy",
                "mp4" or "mov" => text ? "mov_text" : null,
                "webm" => text ? "webvtt" : null,
                _ => null,
            };
            if (codec is null) { dropped++; continue; }
            args.AddRange(["-map", $"0:{subtitle.Index}", $"-c:s:{index++}", codec]);
        }
        if (dropped > 0) warnings.Add(Loc.T("Субтитры ({0}) не поддерживаются форматом {1} и будут пропущены.", dropped, format.Title));
        if (format.Id == "mkv") args.AddRange(["-map", "0:t?", "-c:t", "copy"]); // шрифты субтитров
    }

    private static IEnumerable<string> VideoQuality(string encoder, ConversionOptions o)
    {
        var args = new List<string>();
        if (encoder is "libx264" or "libx265") args.AddRange(["-preset", "medium"]);
        if (encoder == "libsvtav1") args.AddRange(["-preset", "8"]);
        if (encoder == "libaom-av1") args.AddRange(["-cpu-used", "6", "-row-mt", "1"]);
        if (encoder == "libvpx-vp9") args.AddRange(["-row-mt", "1", "-cpu-used", "2"]);

        if (o.VideoBitrateK is int kbps)
        {
            args.AddRange(["-b:v", $"{kbps}k"]);
            return args;
        }
        var q = o.Quality == Quality.Custom ? Quality.High : o.Quality;
        var value = o.Crf?.ToString(CultureInfo.InvariantCulture) ?? encoder switch
        {
            "libx265" => Pick(q, "20", "22", "26", "30"),
            "libsvtav1" or "libaom-av1" => Pick(q, "22", "28", "35", "42"),
            "libvpx-vp9" => Pick(q, "24", "30", "34", "40"),
            "mpeg4" => Pick(q, "2", "3", "5", "8"),
            _ => Pick(q, "18", "20", "23", "28"),
        };
        if (encoder == "mpeg4") args.AddRange(["-q:v", Math.Clamp(int.Parse(value, CultureInfo.InvariantCulture), 1, 31).ToString()]);
        else if (encoder.EndsWith("_nvenc")) args.AddRange(["-rc", "vbr", "-cq", value, "-b:v", "0"]);
        else if (encoder.EndsWith("_qsv")) args.AddRange(["-global_quality", value]);
        else if (encoder.EndsWith("_amf")) args.AddRange(["-rc", "cqp", "-qp_i", value, "-qp_p", value]);
        else if (encoder is "libvpx-vp9" or "libaom-av1") args.AddRange(["-crf", value, "-b:v", "0"]);
        else args.AddRange(["-crf", value]);
        return args;
    }

    private static ConversionPlan BuildImage(MediaInfo media, OutputFormat format, ConversionOptions o, FFmpeg ffmpeg)
    {
        if (media.Kind != MediaKind.Image) throw new ConversionException(Loc.T("Для этого формата нужно изображение."));
        var image = media.Video.First();
        var warnings = new List<string>();
        var encoder = Presets.FirstAvailable(format.VideoEncoders, ffmpeg);
        var animatedOutput = media.IsAnimated && format.Id is "gif" or "webp";
        if (animatedOutput && format.Id == "webp")
        {
            Require(["libwebp_anim"], "libwebp_anim", format, ffmpeg);
            encoder = "libwebp_anim";
        }

        var args = new List<string> { "-map", "0:v:0", "-map_metadata", "0", "-c:v", encoder };
        // SVG — векторный: нужный размер задаётся при растеризации, без потери чёткости.
        var svg = Presets.IsSvg(media);
        var scale = o.Height is int h && !svg ? $"scale=-1:{h}:flags=lanczos" : null;
        if (o.Height > image.Height && !svg) warnings.Add(Loc.T("Увеличение разрешения не добавит деталей."));

        var mayHaveAlpha = image.PixelFormat.StartsWith("rgba") || image.PixelFormat.StartsWith("bgra")
            || image.PixelFormat.StartsWith("argb") || image.PixelFormat.StartsWith("abgr")
            || image.PixelFormat.StartsWith("yuva") || image.PixelFormat.StartsWith("gbrap")
            || image.PixelFormat.StartsWith("ya") || image.PixelFormat == "pal8";
        if (mayHaveAlpha && format.Id is "jpg" or "bmp")
        {
            warnings.Add(Loc.T("{0} здесь сохраняется без прозрачности: прозрачные области станут белыми.", format.Title));
            var filter = "format=rgba,split[a][b];[a]drawbox=c=white:replace=1:t=fill[w];[w][b]overlay=format=auto";
            if (scale is not null) filter += "," + scale;
            args.AddRange(["-vf", filter]);
        }
        else if (scale is not null) args.AddRange(["-vf", scale]);

        var q = o.Quality == Quality.Custom ? Quality.High : o.Quality;
        var reencodes = false;
        if (format.Id == "jpg")
        {
            args.AddRange(["-q:v", o.Crf is int c ? Math.Clamp(c, 2, 31).ToString() : Pick(q, "2", "3", "5", "8")]);
            args.AddRange(["-pix_fmt", q == Quality.Maximum ? "yuvj444p" : "yuvj420p"]);
            reencodes = true;
        }
        else if (format.Id == "webp")
        {
            if (q == Quality.Maximum) args.AddRange(["-lossless", "1"]);
            else
            {
                // Для WebP поле «значение качества» — это -quality 0–100.
                args.AddRange(["-quality", o.Crf?.ToString(CultureInfo.InvariantCulture) ?? Pick(q, "95", "90", "80", "60")]);
                reencodes = true;
            }
        }

        if (animatedOutput) args.AddRange(["-loop", "0"]);
        else
        {
            if (media.IsAnimated) warnings.Add(Loc.T("Будет сохранён только первый кадр анимации."));
            args.AddRange(["-frames:v", "1"]);
            if (format.Muxer == "image2") args.AddRange(["-update", "1"]);
        }
        if (media.Path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || media.Path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
            warnings.Add(Loc.T("Метаданные фотографии (EXIF) могут не сохраниться."));

        return new ConversionPlan(args, warnings, reencodes)
        {
            HasVideo = true,
            InputOptions = svg && o.Height is int height
                ? ["-height", height.ToString(CultureInfo.InvariantCulture), "-width", "0", "-keep_ar", "1"] : [],
        };
    }

    private static bool CanCopy(string[] allowed, string codec) => allowed.Contains("*") || allowed.Contains(codec);

    private static void Require(string[] allowed, string encoder, OutputFormat format, FFmpeg ffmpeg)
    {
        if (!allowed.Contains(encoder))
            throw new ConversionException(Loc.T("Кодировщик {0} не подходит для формата {1}.", encoder, format.Title));
        if (!ffmpeg.Encoders.Contains(encoder))
            throw new ConversionException(Loc.T("Кодировщика {0} нет в вашей сборке FFmpeg.", encoder));
    }

    private static string Pick(Quality quality, string maximum, string high, string balanced, string small) =>
        quality switch { Quality.Maximum => maximum, Quality.High => high, Quality.Balanced => balanced, _ => small };
}

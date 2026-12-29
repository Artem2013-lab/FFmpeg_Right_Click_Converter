namespace FFmpegConverter;

public enum Quality { Maximum, High, Balanced, Small, Custom }

/// <summary>Выходной формат (контейнер) и подходящие ему кодировщики. Первый кодировщик — по умолчанию.</summary>
public sealed record OutputFormat(
    string Id, string Title, MediaKind Kind, string Muxer,
    string[] VideoEncoders, string[] AudioEncoders, string[] CopyVideo, string[] CopyAudio);

public sealed record ConversionOptions(string Format)
{
    /// <summary>null — автоматически (копировать без потерь, если возможно); "copy" или имя кодировщика.</summary>
    public string? VideoCodec { get; init; }
    public string? AudioCodec { get; init; }
    public Quality Quality { get; init; } = Quality.High;
    public int? Crf { get; init; }
    public int? VideoBitrateK { get; init; }
    public int? AudioBitrateK { get; init; }
    public int? Height { get; init; }
    public int? Fps { get; init; }
    /// <summary>Профиль совместимости; задаёт кодеки, размер и частоту кадров сам.</summary>
    public string? Profile { get; init; }
    /// <summary>Ширина результата и фрагмент в секундах — используются при создании GIF из видео.</summary>
    public int? Width { get; init; }
    public double? Start { get; init; }
    public double? End { get; init; }
}

/// <summary>Готовый набор параметров под устройство. LongSide/ShortSide — рамка, в которую вписывается кадр.</summary>
public sealed record CompatibilityProfile(
    string Id, string Title, string Description, string Format, string VideoEncoder, string AudioEncoder,
    int LongSide, int ShortSide, int MaxFps, Quality Quality, string[] VideoArguments);

public sealed record QuickOperation(string Id, string Title, MediaKind Kind, bool OpensSettings, string? Format = null);

public static class Presets
{
    private static readonly string[] H26x =
        ["libx264", "libx265", "h264_nvenc", "hevc_nvenc", "h264_qsv", "hevc_qsv", "h264_amf", "hevc_amf"];
    private static readonly string[] Av1 = ["libsvtav1", "libaom-av1", "av1_nvenc", "av1_qsv", "av1_amf"];

    public static readonly CompatibilityProfile[] Profiles =
    [
        new("tv1080", "Телевизоры и приставки (H.264, 1080p)",
            "MP4, H.264 High 4.1, до 1920×1080 и 30 кадр/с, стерео AAC. Самый совместимый вариант для Full HD.",
            "mp4", "libx264", "aac", 1920, 1080, 30, Quality.High,
            ["-profile:v", "high", "-level:v", "4.1", "-maxrate", "20M", "-bufsize", "40M"]),
        new("old720", "Старые устройства (H.264, 720p)",
            "MP4, H.264 Main 3.1, до 1280×720 и 30 кадр/с, стерео AAC.",
            "mp4", "libx264", "aac", 1280, 720, 30, Quality.High,
            ["-profile:v", "main", "-level:v", "3.1", "-maxrate", "10M", "-bufsize", "14M"]),
        new("hevc4k", "Новые телефоны и 4K-телевизоры (H.265)",
            "MP4, H.265, до 3840×2160 и 60 кадр/с. Файл меньше, но старые устройства его не откроют.",
            "mp4", "libx265", "aac", 3840, 2160, 60, Quality.High, []),
        new("web", "Для сайта (WebM, VP9)",
            "WebM, VP9 и Opus, до 1920×1080. Для современных браузеров; кодируется медленно.",
            "webm", "libvpx-vp9", "libopus", 1920, 1080, 60, Quality.High, []),
        new("small", "Для мессенджера (720p, маленький файл)",
            "MP4, H.264 Main, до 1280×720 и 30 кадр/с, сильное сжатие.",
            "mp4", "libx264", "aac", 1280, 720, 30, Quality.Small, ["-profile:v", "main"]),
    ];

    public static CompatibilityProfile GetProfile(string id) =>
        Profiles.FirstOrDefault(p => p.Id == id) ?? throw new ConversionException(Loc.T("Неизвестный профиль: ") + id);

    public static bool IsAvailable(CompatibilityProfile profile, FFmpeg ffmpeg) =>
        ffmpeg.Muxers.Contains(Get(profile.Format).Muxer)
        && ffmpeg.Encoders.Contains(profile.VideoEncoder) && ffmpeg.Encoders.Contains(profile.AudioEncoder);

    public static ConversionOptions OptionsFor(CompatibilityProfile profile) =>
        new(profile.Format) { Profile = profile.Id, Quality = profile.Quality };

    public static readonly OutputFormat[] Formats =
    [
        new("mp4", "MP4", MediaKind.Video, "mp4", [.. H26x, .. Av1, "mpeg4"],
            ["aac", "libmp3lame", "ac3"], ["h264", "hevc", "av1", "mpeg4"], ["aac", "mp3", "ac3", "eac3"]),
        new("mkv", "MKV", MediaKind.Video, "matroska", [.. H26x, .. Av1, "libvpx-vp9", "mpeg4"],
            ["aac", "libopus", "libmp3lame", "libvorbis", "flac", "ac3"], ["*"], ["*"]),
        new("mov", "MOV", MediaKind.Video, "mov", [.. H26x, "mpeg4"],
            ["aac", "ac3", "pcm_s16le"], ["h264", "hevc", "mpeg4", "prores"], ["aac", "mp3", "ac3", "pcm_s16le", "alac"]),
        new("avi", "AVI", MediaKind.Video, "avi", ["mpeg4", "libx264"],
            ["libmp3lame", "ac3", "pcm_s16le"], ["mpeg4", "mjpeg"], ["mp3", "ac3", "pcm_s16le"]),
        new("webm", "WebM", MediaKind.Video, "webm", ["libvpx-vp9", .. Av1],
            ["libopus", "libvorbis"], ["vp8", "vp9", "av1"], ["opus", "vorbis"]),

        new("mp3", "MP3", MediaKind.Audio, "mp3", [], ["libmp3lame"], [], ["mp3"]),
        new("wav", "WAV", MediaKind.Audio, "wav", [], ["pcm_s16le", "pcm_s24le"], [], ["pcm_s16le", "pcm_s24le"]),
        new("flac", "FLAC", MediaKind.Audio, "flac", [], ["flac"], [], ["flac"]),
        new("m4a", "M4A (AAC)", MediaKind.Audio, "ipod", [], ["aac", "alac"], [], ["aac", "alac"]),
        new("aac", "AAC (ADTS)", MediaKind.Audio, "adts", [], ["aac"], [], ["aac"]),
        new("opus", "Opus", MediaKind.Audio, "opus", [], ["libopus"], [], ["opus"]),
        new("ogg", "OGG", MediaKind.Audio, "ogg", [], ["libvorbis", "libopus", "flac"], [], ["vorbis", "opus", "flac"]),
        new("mka", "MKA (копия дорожки)", MediaKind.Audio, "matroska", [],
            ["flac", "libopus", "aac"], [], ["*"]),

        new("jpg", "JPEG", MediaKind.Image, "image2", ["mjpeg"], [], [], []),
        new("png", "PNG", MediaKind.Image, "image2", ["png"], [], [], []),
        new("webp", "WebP", MediaKind.Image, "webp", ["libwebp"], [], [], []),
        new("bmp", "BMP", MediaKind.Image, "image2", ["bmp"], [], [], []),
        new("tiff", "TIFF", MediaKind.Image, "image2", ["tiff"], [], [], []),
        new("gif", "GIF", MediaKind.Image, "gif", ["gif"], [], [], []),
    ];

    public static OutputFormat Get(string id) =>
        Formats.FirstOrDefault(f => f.Id == id) ?? throw new ConversionException(Loc.T("Неизвестный формат: ") + id);

    public static bool IsAvailable(OutputFormat format, FFmpeg ffmpeg) =>
        ffmpeg.Muxers.Contains(format.Muxer)
        && format.VideoEncoders.Concat(format.AudioEncoders).Any(ffmpeg.Encoders.Contains);

    /// <summary>Форматы, в которые можно превратить данный файл этой сборкой FFmpeg.</summary>
    public static IEnumerable<OutputFormat> FormatsFor(MediaInfo media, FFmpeg ffmpeg) =>
        Formats.Where(f => IsAvailable(f, ffmpeg) && media.Kind switch
        {
            MediaKind.Video => f.Kind == MediaKind.Video || f.Id == "gif" || (f.Kind == MediaKind.Audio && media.Audio.Any()),
            _ when IsSvg(media) => f.Id == "png",
            _ => f.Kind == media.Kind,
        });

    public static bool IsSvg(MediaInfo media) => media.Path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);

    public static readonly QuickOperation[] Operations =
    [
        new("mp4", "Конвертировать в MP4", MediaKind.Video, false, "mp4"),
        new("mkv", "Конвертировать в MKV", MediaKind.Video, false, "mkv"),
        new("avi", "Конвертировать в AVI", MediaKind.Video, false, "avi"),
        new("webm", "Конвертировать в WebM", MediaKind.Video, false, "webm"),
        new("vcodec", "Изменить видеокодек…", MediaKind.Video, true),
        new("acodec", "Изменить аудиокодек…", MediaKind.Video, true),
        new("mov", "Конвертировать в MOV", MediaKind.Video, false, "mov"),
        new("gif", "Создать GIF", MediaKind.Video, false, "gif"),
        new("gifsettings", "GIF: выбрать фрагмент…", MediaKind.Video, true, "gif"),
        new("extract", "Извлечь аудио", MediaKind.Video, false),
        new("resize", "Изменить разрешение…", MediaKind.Video, true),
        new("compress", "Сжать видео…", MediaKind.Video, true),
        new("vsettings", "Дополнительные настройки…", MediaKind.Video, true),

        new("to-mp3", "Конвертировать в MP3", MediaKind.Audio, false, "mp3"),
        new("to-wav", "Конвертировать в WAV", MediaKind.Audio, false, "wav"),
        new("to-flac", "Конвертировать в FLAC", MediaKind.Audio, false, "flac"),
        new("to-aac", "Конвертировать в AAC (.m4a)", MediaKind.Audio, false, "m4a"),
        new("to-opus", "Конвертировать в Opus", MediaKind.Audio, false, "opus"),
        new("to-ogg", "Конвертировать в OGG", MediaKind.Audio, false, "ogg"),
        new("bitrate", "Качество и битрейт…", MediaKind.Audio, true),
        new("asettings", "Дополнительные настройки…", MediaKind.Audio, true),

        new("jpg", "Конвертировать в JPG", MediaKind.Image, false, "jpg"),
        new("png", "Конвертировать в PNG", MediaKind.Image, false, "png"),
        new("webp", "Конвертировать в WEBP", MediaKind.Image, false, "webp"),
        new("bmp", "Конвертировать в BMP", MediaKind.Image, false, "bmp"),
        new("togif", "Конвертировать в GIF", MediaKind.Image, false, "gif"),
        new("iquality", "Изменить качество…", MediaKind.Image, true),
        new("iresize", "Изменить разрешение…", MediaKind.Image, true),
        new("isettings", "Дополнительные настройки…", MediaKind.Image, true),
    ];

    /// <summary>Начальные настройки для пункта меню (или для файла, добавленного вручную, если operationId == null).</summary>
    public static ConversionOptions OptionsFor(string? operationId, MediaInfo media, FFmpeg ffmpeg)
    {
        var operation = Operations.FirstOrDefault(o => o.Id == operationId);
        if (operation is not null && operation.Kind != media.Kind)
            throw new ConversionException(Loc.T("Операция «{0}» не подходит для этого файла.", Loc.T(operation.Title)));

        if (operationId == "extract")
        {
            // Дорожка копируется без перекодирования в подходящий ей контейнер.
            var codec = media.Audio.FirstOrDefault()?.Codec
                ?? throw new ConversionException(Loc.T("В этом видео нет звуковой дорожки."));
            var target = codec switch
            {
                "aac" or "alac" => "m4a", "mp3" => "mp3", "opus" => "opus", "vorbis" => "ogg",
                "flac" => "flac", "pcm_s16le" or "pcm_s24le" => "wav", _ => "mka",
            };
            return new(target) { AudioCodec = "copy" };
        }

        var format = operation?.Format ?? DefaultFormat(media);
        var options = new ConversionOptions(format);
        return operationId switch
        {
            "compress" => options with { VideoCodec = FirstAvailable(Get(format).VideoEncoders, ffmpeg), Quality = Quality.Balanced },
            "vcodec" => options with { VideoCodec = FirstAvailable(Get(format).VideoEncoders, ffmpeg) },
            "resize" => options with { Height = 720 },
            "iresize" => options with { Height = 1080 },
            _ => options,
        };
    }

    private static string DefaultFormat(MediaInfo media)
    {
        if (IsSvg(media)) return "png";
        var extension = Path.GetExtension(media.Path).TrimStart('.').ToLowerInvariant();
        extension = extension switch { "jpeg" => "jpg", "tif" => "tiff", _ => extension };
        var same = Formats.FirstOrDefault(f => f.Id == extension && f.Kind == media.Kind);
        return same?.Id ?? media.Kind switch { MediaKind.Video => "mp4", MediaKind.Audio => "mp3", _ => "jpg" };
    }

    public static string FirstAvailable(string[] encoders, FFmpeg ffmpeg) =>
        encoders.FirstOrDefault(ffmpeg.Encoders.Contains)
        ?? throw new ConversionException(Loc.T("В вашей сборке FFmpeg нет нужного кодировщика: ") + string.Join(", ", encoders));
}

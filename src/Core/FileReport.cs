using System.Globalization;
using System.Text;
using System.Text.Json;

namespace FFmpegConverter;

/// <summary>Сведения о файле: формат, кодеки и параметры дорожек. Файл только читается.</summary>
public static class FileReport
{
    public static async Task<string> BuildAsync(string path, FFmpeg? ffmpeg, CancellationToken token = default)
    {
        var basic = Basic(path);
        var technical = await TechnicalAsync(path, ffmpeg, token);
        return technical.Length == 0 ? basic : basic + Environment.NewLine + Environment.NewLine + technical;
    }

    /// <summary>Свойства из файловой системы: мгновенно, без запуска внешних программ.</summary>
    public static string Basic(string path)
    {
        path = Path.GetFullPath(path);
        var file = new FileInfo(path);
        if (!file.Exists) throw new ConversionException(Loc.T("Файл не найден: ") + path);
        var report = new StringBuilder();
        var extension = FileHandlers.Extension(path);
        Line(report, "Имя", file.Name);
        var folder = file.DirectoryName ?? "";
        Line(report, "Папка", folder.Length == 0 || Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar);
        Line(report, "Расширение", extension.Length > 0 ? extension.ToUpperInvariant() : "—");
        Line(report, "Размер", Size(file.Length));
        Line(report, "Изменён", file.LastWriteTime.ToString("g", CultureInfo.CurrentCulture));
        return report.ToString().TrimEnd();
    }

    /// <summary>FFprobe «читает» и обычный текст как видео, поэтому запускается только для мультимедиа.</summary>
    public static bool HasTechnical(string path)
    {
        var extension = FileHandlers.Extension(path);
        return MediaInfo.VideoExtensions.Contains(extension) || MediaInfo.AudioExtensions.Contains(extension)
            || MediaInfo.ImageExtensions.Contains(extension);
    }

    /// <summary>Контейнер и дорожки по данным FFprobe; пустая строка — файл не мультимедийный.</summary>
    public static async Task<string> TechnicalAsync(string path, FFmpeg? ffmpeg, CancellationToken token = default)
    {
        if (!HasTechnical(path)) return "";
        if (ffmpeg is null) return Loc.T("Чтобы увидеть кодеки и дорожки, нужен FFmpeg.");
        path = Path.GetFullPath(path);
        List<string> arguments = ["-v", "error", "-show_format", "-show_streams", "-show_chapters", "-of", "json",
            .. MediaInfo.InputArguments(path)];
        var result = await FFmpeg.RunAsync(ffmpeg.FfprobePath, arguments, token, TimeSpan.FromMinutes(1));
        if (result.ExitCode != 0)
            throw new ConversionException(Loc.T("FFprobe не смог прочитать файл:\n") + result.Error.Trim());
        var report = new StringBuilder();
        Append(report, result.Output, FileHandlers.Extension(path));
        return report.ToString().Trim();
    }

    /// <summary>Привычное название кодека вместо длинного перечисления из FFprobe.</summary>
    public static string CodecName(string codec) => codec switch
    {
        "" => "",
        "h264" => "H.264 (AVC)", "hevc" => "H.265 (HEVC)", "av1" => "AV1", "vp8" => "VP8", "vp9" => "VP9",
        "mpeg4" => "MPEG-4 Part 2", "mpeg2video" => "MPEG-2", "mpeg1video" => "MPEG-1", "mjpeg" => "Motion JPEG",
        "prores" => "ProRes", "theora" => "Theora", "wmv1" => "WMV 7", "wmv2" => "WMV 8", "wmv3" => "WMV 9",
        "aac" => "AAC", "mp3" => "MP3", "mp2" => "MP2", "opus" => "Opus", "vorbis" => "Vorbis", "flac" => "FLAC",
        "alac" => "ALAC", "ac3" => "AC-3", "eac3" => "E-AC-3", "dts" => "DTS", "truehd" => "TrueHD", "wmav2" => "WMA",
        "png" => "PNG", "gif" => "GIF", "webp" => "WebP", "bmp" => "BMP", "tiff" => "TIFF",
        "subrip" => "SubRip (SRT)", "ass" => "ASS", "webvtt" => "WebVTT", "mov_text" => "MP4 Timed Text",
        "hdmv_pgs_subtitle" => "PGS", "dvd_subtitle" => "VobSub",
        _ when codec.StartsWith("pcm_", StringComparison.Ordinal) => "PCM (" + codec[4..] + ")",
        _ => codec.ToUpperInvariant(),
    };

    // Один демультиплексор FFmpeg обслуживает несколько форматов, поэтому название уточняется по расширению.
    private static string Container(string formatName, string longName, string extension) => formatName switch
    {
        "mov,mp4,m4a,3gp,3g2,mj2" => extension is "mov" or "m4a" or "3gp" ? extension.ToUpperInvariant() : "MP4",
        "matroska,webm" => extension == "webm" ? "WebM" : extension == "mka" ? "MKA" : "MKV",
        "avi" => "AVI", "mp3" => "MP3", "wav" => "WAV", "flac" => "FLAC", "ogg" => "OGG", "gif" => "GIF",
        "image2" or "png_pipe" or "jpeg_pipe" or "webp_pipe" or "bmp_pipe" or "tiff_pipe" => extension.ToUpperInvariant(),
        _ => longName.Length > 0 ? longName : formatName,
    };

    /// <summary>Разбирает JSON от ffprobe и дописывает разделы отчёта.</summary>
    public static void Append(StringBuilder report, string json, string extension = "")
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.TryGetProperty("format", out var format))
        {
            report.AppendLine();
            Line(report, "Контейнер", Container(Text(format, "format_name"), Text(format, "format_long_name"), extension));
            if (Number(format, "duration") is > 0 and var seconds) Line(report, "Длительность", Timecode.Format(Math.Round(seconds, 2)));
            if (Number(format, "bit_rate") is > 0 and var rate) Line(report, "Общий битрейт", BitRate(rate));
            if (Tag(format, "title") is { Length: > 0 } title) Line(report, "Название", title);
        }

        if (root.TryGetProperty("streams", out var streams))
            foreach (var stream in streams.EnumerateArray())
            {
                var type = Text(stream, "codec_type");
                var cover = stream.TryGetProperty("disposition", out var d) && Number(d, "attached_pic") == 1;
                report.AppendLine().AppendLine(Loc.T("Дорожка {0}: {1}", (int)Number(stream, "index") + 1, type switch
                {
                    "video" => cover ? Loc.T("Обложка") : Loc.T("Видео"),
                    "audio" => Loc.T("Звук"),
                    "subtitle" => Loc.T("Субтитры"),
                    _ => type.Length > 0 ? type : Loc.T("Данные"),
                }));
                Line(report, "Кодек", CodecName(Text(stream, "codec_name")));
                var profile = Text(stream, "profile");
                if (profile.Length > 0 && profile != "unknown")
                    Line(report, "Профиль", profile + (Number(stream, "level") is > 0 and var level && type == "video" ? $" · level {level}" : ""));
                if (type == "video")
                {
                    if (Number(stream, "width") > 0) Line(report, "Разрешение", $"{Number(stream, "width")}×{Number(stream, "height")}");
                    if (Text(stream, "display_aspect_ratio") is { Length: > 0 } aspect && aspect != "0:1") Line(report, "Пропорции", aspect);
                    if (Ratio(Text(stream, "avg_frame_rate")) is > 0 and var fps)
                        Line(report, "Частота кадров", fps.ToString("0.###", CultureInfo.CurrentCulture));
                    Line(report, "Формат пикселей", Text(stream, "pix_fmt"));
                    Line(report, "Цветовое пространство", string.Join(" / ", new[] { "color_space", "color_primaries", "color_transfer" }
                        .Select(n => Text(stream, n)).Where(v => v.Length > 0 && v != "unknown").Distinct()));
                    if (Text(stream, "color_transfer") is "smpte2084" or "arib-std-b67") Line(report, "HDR", Loc.T("Да"));
                }
                if (type == "audio")
                {
                    if (Number(stream, "sample_rate") is > 0 and var samples) Line(report, "Частота дискретизации", $"{samples} Hz");
                    var channels = Number(stream, "channels");
                    if (channels > 0) Line(report, "Каналы", $"{channels}" + (Text(stream, "channel_layout") is { Length: > 0 } layout ? $" ({layout})" : ""));
                }
                if (Number(stream, "bit_rate") is > 0 and var bitRate) Line(report, "Битрейт", BitRate(bitRate));
                if (Tag(stream, "language") is { Length: > 0 } language && language != "und") Line(report, "Язык дорожки", language);
                if (Tag(stream, "title") is { Length: > 0 } name) Line(report, "Название", name);
            }

        if (root.TryGetProperty("chapters", out var chapters) && chapters.GetArrayLength() > 0)
        {
            report.AppendLine();
            Line(report, "Глав", chapters.GetArrayLength().ToString(CultureInfo.CurrentCulture));
        }
    }

    public static string Size(long bytes) => bytes < 1024 * 1024
        ? $"{bytes / 1024.0:0.#} KB" : bytes < 1024L * 1024 * 1024 ? $"{bytes / 1048576.0:0.##} MB" : $"{bytes / 1073741824.0:0.##} GB";

    private static string BitRate(double bits) => bits >= 1_000_000 ? $"{bits / 1e6:0.##} Mbit/s" : $"{bits / 1000:0} kbit/s";

    private static void Line(StringBuilder report, string label, string? value)
    {
        // Значения из метаданных не должны разрывать строки отчёта.
        if (!string.IsNullOrEmpty(value))
            report.Append(Loc.T(label)).Append(": ").AppendLine(new string(value.Select(c => char.IsControl(c) ? ' ' : c).ToArray()));
    }

    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value.ToString() : "";

    private static string Tag(JsonElement element, string name) =>
        element.TryGetProperty("tags", out var tags) ? Text(tags, name) : "";

    private static double Number(JsonElement element, string name) =>
        double.TryParse(Text(element, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;

    private static double Ratio(string text)
    {
        var parts = text.Split('/');
        return parts.Length == 2 && double.TryParse(parts[0], CultureInfo.InvariantCulture, out var a)
            && double.TryParse(parts[1], CultureInfo.InvariantCulture, out var b) && b != 0 ? a / b : 0;
    }
}

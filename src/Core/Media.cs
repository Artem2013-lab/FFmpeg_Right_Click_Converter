using System.Globalization;
using System.Text.Json;

namespace FFmpegConverter;

public enum MediaKind { Video, Audio, Image }

public sealed record StreamInfo(
    int Index, string Type, string Codec, int Width, int Height, string PixelFormat,
    double Fps, int Channels, int SampleRate, bool AttachedPicture, string ColorTransfer, long Frames);

public sealed record MediaInfo(
    string Path, MediaKind Kind, string Container, double Duration, long Size, IReadOnlyList<StreamInfo> Streams)
{
    public static readonly string[] VideoExtensions =
        ["mp4", "mkv", "avi", "mov", "webm", "wmv", "flv", "mpg", "mpeg", "m4v", "ts", "m2ts", "3gp", "ogv", "vob"];
    public static readonly string[] AudioExtensions =
        ["mp3", "wav", "flac", "aac", "m4a", "ogg", "opus", "wma", "aif", "aiff", "ac3", "mka", "amr"];
    public static readonly string[] ImageExtensions =
        ["jpg", "jpeg", "png", "webp", "bmp", "tif", "tiff", "gif"];
    /// <summary>Только входной формат: превращается в PNG.</summary>
    public static readonly string[] VectorExtensions = ["svg"];

    public IEnumerable<StreamInfo> Video => Streams.Where(s => s.Type == "video" && !s.AttachedPicture);
    public IEnumerable<StreamInfo> Audio => Streams.Where(s => s.Type == "audio");
    public IEnumerable<StreamInfo> Subtitles => Streams.Where(s => s.Type == "subtitle");
    public bool IsAnimated => Kind == MediaKind.Image && Video.Any(v => v.Frames > 1);

    public static async Task<MediaInfo> ProbeAsync(FFmpeg ffmpeg, string path, CancellationToken token = default)
    {
        path = System.IO.Path.GetFullPath(path);
        if (!File.Exists(path)) throw new ConversionException(Loc.T("Файл не найден: ") + path);
        var extension = System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        var isImage = ImageExtensions.Contains(extension) || VectorExtensions.Contains(extension);

        var arguments = new List<string> { "-v", "error", "-show_format", "-show_streams", "-of", "json" };
        if (isImage) arguments.Add("-count_packets"); // для распознавания анимации
        arguments.AddRange(InputArguments(path));

        var result = await FFmpeg.RunAsync(ffmpeg.FfprobePath, arguments, token);
        if (result.ExitCode != 0)
            throw new ConversionException(Loc.T("FFprobe не смог прочитать файл:\n") + result.Error.Trim());

        using var json = JsonDocument.Parse(result.Output);
        var streams = new List<StreamInfo>();
        if (json.RootElement.TryGetProperty("streams", out var list))
            foreach (var s in list.EnumerateArray())
            {
                var attached = s.TryGetProperty("disposition", out var d) && Number(d, "attached_pic") == 1;
                var frames = (long)Number(s, "nb_read_packets");
                if (frames == 0) frames = (long)Number(s, "nb_frames");
                streams.Add(new StreamInfo(
                    (int)Number(s, "index"), Text(s, "codec_type"), Text(s, "codec_name"),
                    (int)Number(s, "width"), (int)Number(s, "height"), Text(s, "pix_fmt"),
                    Ratio(Text(s, "avg_frame_rate")), (int)Number(s, "channels"), (int)Number(s, "sample_rate"),
                    attached, Text(s, "color_transfer"), frames));
            }

        var format = json.RootElement.TryGetProperty("format", out var f) ? f : default;
        var hasVideo = streams.Any(s => s.Type == "video" && !s.AttachedPicture);
        var hasAudio = streams.Any(s => s.Type == "audio");
        var kind = isImage && hasVideo ? MediaKind.Image
            : hasVideo ? MediaKind.Video
            : hasAudio ? MediaKind.Audio
            : throw new ConversionException(Loc.T("В файле нет видео, аудио или изображения."));

        return new MediaInfo(path, kind, Text(format, "format_name"), Number(format, "duration"),
            new FileInfo(path).Length, streams);
    }

    /// <summary>Аргументы входного файла: только локальные файлы, имя никогда не считается шаблоном.</summary>
    public static IEnumerable<string> InputArguments(string path)
    {
        var arguments = new List<string> { "-protocol_whitelist", "file" };
        // Без этого «фото%d.png» читалось бы как последовательность фото1.png, фото2.png…
        var extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
        if (path.Contains('%') && extension is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".tif" or ".tiff")
            arguments.AddRange(["-pattern_type", "none"]);
        arguments.AddRange(["-i", path]);
        return arguments;
    }

    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            ? value.ToString() : "";

    private static double Number(JsonElement element, string name) =>
        double.TryParse(Text(element, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;

    private static double Ratio(string text)
    {
        var parts = text.Split('/');
        return parts.Length == 2
            && double.TryParse(parts[0], CultureInfo.InvariantCulture, out var a)
            && double.TryParse(parts[1], CultureInfo.InvariantCulture, out var b) && b != 0 ? a / b : 0;
    }
}

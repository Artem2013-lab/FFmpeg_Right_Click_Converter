namespace FFmpegConverter;

/// <summary>
/// Точка расширения: каждому типу файлов — свой обработчик и свой внешний инструмент.
/// Сейчас конвертирует только FFmpeg; документы и архивы описаны, но не реализованы (см. FORMATS.md).
/// </summary>
public interface IFileHandler
{
    IReadOnlyList<string> Extensions { get; }
    /// <summary>null, если файл можно обработать, иначе объяснение для пользователя.</summary>
    string? Unavailable(FFmpeg ffmpeg);
}

public static class FileHandlers
{
    private sealed class Handler(IReadOnlyList<string> extensions, Func<FFmpeg, string?> unavailable) : IFileHandler
    {
        public IReadOnlyList<string> Extensions => extensions;
        public string? Unavailable(FFmpeg ffmpeg) => unavailable(ffmpeg);
    }

    public static readonly IReadOnlyList<IFileHandler> All =
    [
        new Handler(["svg"], f => f.Decoders.Contains("librsvg") ? null
            : Loc.T("Ваша сборка FFmpeg не читает SVG (нужна сборка с librsvg, например от BtbN).")),
        new Handler(["pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "odt", "ods", "odp", "rtf", "txt"],
            _ => Loc.T("Документы пока не поддерживаются: FFmpeg их не конвертирует.")),
        new Handler(["zip", "7z", "rar", "tar", "gz", "bz2", "xz"],
            _ => Loc.T("Архивы пока не поддерживаются: FFmpeg их не конвертирует.")),
    ];

    /// <summary>Обычные видео, аудио и картинки обрабатывает FFmpeg — отдельной записи им не нужно.</summary>
    public static string? Unavailable(string path, FFmpeg ffmpeg)
    {
        var extension = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        return All.FirstOrDefault(h => h.Extensions.Contains(extension))?.Unavailable(ffmpeg);
    }
}

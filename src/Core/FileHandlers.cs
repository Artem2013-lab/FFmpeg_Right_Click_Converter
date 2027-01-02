namespace FFmpegConverter;

public enum FileCategory { Media, Svg, Document, Archive, Markdown }

/// <summary>Действие над файлом, которое выполняет внешний инструмент (кроме FFmpeg).</summary>
public sealed record FileOperation(string Id, string Title, FileCategory Category);

/// <summary>Параметры одной задачи внешнего инструмента. Password никогда не попадает в журнал и настройки.</summary>
public sealed record ToolTask(string Operation, IReadOnlyList<string> Inputs)
{
    public string? Folder { get; init; }
    public string? Name { get; init; }
    public string? Password { get; init; }
    /// <summary>Уровень сжатия архива: 0 (без сжатия) … 9.</summary>
    public int Level { get; init; } = 5;
    /// <summary>SVG → PNG: ширина в пикселях; null — размер из самого SVG.</summary>
    public int? Width { get; init; }
    /// <summary>Трассировка: число цветовых проходов, отсев мелких пятен, сглаживание, удаление фона.</summary>
    public int Colors { get; init; } = 8;
    public int Speckles { get; init; } = 2;
    public bool Smooth { get; init; } = true;
    public bool RemoveBackground { get; init; }
    /// <summary>Путь FFmpeg для операций, которым он нужен дополнительно (растровые форматы из SVG).</summary>
    public string? FfmpegPath { get; init; }
}

/// <summary>
/// Точка расширения: новый тип файлов — это новый обработчик в FileHandlers.All.
/// Видео, аудио и картинки обрабатывает конвейер FFmpeg (ArgumentBuilder и Converter).
/// </summary>
public interface IFileHandler
{
    FileCategory Category { get; }
    ToolId Tool { get; }
    /// <summary>Расширения, файлы с которыми по умолчанию достаются этому обработчику.</summary>
    IReadOnlyList<string> Extensions { get; }
    IReadOnlyList<FileOperation> OperationsFor(string path);
    /// <summary>false — операция выполняется самой программой или другим инструментом.</summary>
    bool NeedsTool(string operationId) => true;
    /// <summary>Что может потеряться при этой операции. Пустой список — предупреждать не о чем.</summary>
    IReadOnlyList<string> WarningsFor(ToolTask task) => [];
    /// <returns>Путь созданного файла.</returns>
    Task<string> RunAsync(ToolStatus tool, ToolTask task, IProgress<double>? progress, CancellationToken token);
}

public static class FileHandlers
{
    /// <summary>Пункт «сведения о файле»: ничего не конвертирует, поэтому не входит в операции обработчиков.</summary>
    public static readonly FileOperation Info = new("info", "Информация о файле", FileCategory.Media);

    public static readonly IReadOnlyList<IFileHandler> All =
        [new LibreOfficeHandler(), new ArchiveHandler(), new InkscapeHandler(), new MarkdownHandler()];

    public static string Extension(string path) => Path.GetExtension(path).TrimStart('.').ToLowerInvariant();

    public static IFileHandler? Find(string path) => All.FirstOrDefault(h => h.Extensions.Contains(Extension(path)));

    public static IFileHandler For(FileOperation operation) => All.First(h => h.Category == operation.Category);

    /// <summary>Все действия всех обработчиков без повторов.</summary>
    public static IEnumerable<FileOperation> Operations =>
        LibreOfficeHandler.AllOperations.Concat(ArchiveHandler.RepackOperations)
            .Concat(InkscapeHandler.SvgOperations).Append(InkscapeHandler.Trace)
            .Concat(MarkdownHandler.AllOperations);

    public static FileOperation? Operation(string? id) => Operations.FirstOrDefault(o => o.Id == id);

    /// <summary>null, если SVG можно преобразовать (FFmpeg с librsvg или Inkscape), иначе объяснение.</summary>
    public static string? SvgUnavailable(FFmpeg? ffmpeg, ToolStatus? inkscape) =>
        ffmpeg?.Decoders.Contains("librsvg") == true || inkscape?.Found == true ? null
            : Loc.T("Для SVG нужен Inkscape или FFmpeg с поддержкой SVG. Откройте «Настройки» → «Инструменты».");
}

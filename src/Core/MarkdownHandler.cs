using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegConverter;

/// <summary>Markdown и HTML. Сами преобразования выполняет программа; PDF, DOCX и ODT — через LibreOffice.</summary>
public sealed class MarkdownHandler : IFileHandler
{
    private static FileOperation Make(string id, string title) => new(id, title, FileCategory.Markdown);

    public static readonly FileOperation[] AllOperations =
    [
        Make("md-html", "Конвертировать в HTML"), Make("md-txt", "Конвертировать в TXT"),
        Make("md-pdf", "Конвертировать в PDF"), Make("md-docx", "Конвертировать в DOCX"),
        Make("md-odt", "Конвертировать в ODT"),
        Make("html-md", "Конвертировать в Markdown"), Make("html-txt", "Конвертировать в TXT"),
        Make("html-pdf", "Конвертировать в PDF"), Make("html-docx", "Конвертировать в DOCX"),
        Make("html-odt", "Конвертировать в ODT"),
    ];

    private const long MaximumBytes = 10L * 1024 * 1024;
    private static readonly string[] PictureExtensions = ["png", "jpg", "jpeg", "gif", "bmp"];

    public FileCategory Category => FileCategory.Markdown;
    public ToolId Tool => ToolId.LibreOffice;
    public IReadOnlyList<string> Extensions { get; } = ["md", "markdown", "html", "htm"];

    public IReadOnlyList<FileOperation> OperationsFor(string path)
    {
        var extension = FileHandlers.Extension(path);
        if (!Extensions.Contains(extension)) return [];
        var prefix = extension is "html" or "htm" ? "html-" : "md-";
        return AllOperations.Where(o => o.Id.StartsWith(prefix, StringComparison.Ordinal)).ToList();
    }

    public bool NeedsTool(string operationId) => operationId is "md-pdf" or "md-docx" or "md-odt" or "html-pdf" or "html-docx" or "html-odt";

    public IReadOnlyList<string> WarningsFor(ToolTask task) => task.Operation switch
    {
        "md-txt" or "html-txt" => [Loc.T("В обычном тексте не сохраняется оформление и картинки.")],
        "html-md" or "html-pdf" or "html-docx" or "html-odt" => [Loc.T("Стили, скрипты и сложная вёрстка HTML не переносятся.")],
        _ => [],
    };

    /// <summary>
    /// Картинка встраивается, только если это обычный файл из папки документа или ниже: без сети,
    /// без «..» и без чужих файлов.
    /// </summary>
    public static string? LocalPicture(string folder, string address)
    {
        if (address.Length == 0 || address.Contains(':') || address[0] is '/' or '\\' or '#') return null;
        string relative;
        try { relative = Uri.UnescapeDataString(address.Split('?', '#')[0]); }
        catch (UriFormatException) { return null; }
        var parts = relative.Split('/', '\\').Where(p => p is not ("." or "")).ToArray();
        if (parts.Length == 0 || parts.Any(p => p == ".." || p.Contains(':'))) return null;
        var path = folder;
        foreach (var part in parts)
        {
            path = Path.Combine(path, part);
            var info = new FileInfo(path);
            if ((info.Exists || Directory.Exists(path)) && info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        }
        return File.Exists(path) && PictureExtensions.Contains(FileHandlers.Extension(path))
            && new FileInfo(path).Length <= MaximumBytes ? path : null;
    }

    public async Task<string> RunAsync(ToolStatus tool, ToolTask task, IProgress<double>? progress, CancellationToken token)
    {
        var input = Path.GetFullPath(task.Inputs[0]);
        if (!File.Exists(input)) throw new ConversionException(Loc.T("Файл не найден: ") + input);
        if (OperationsFor(input).All(o => o.Id != task.Operation))
            throw new ConversionException(Loc.T("Операция не подходит для этого файла."));
        if (new FileInfo(input).Length > MaximumBytes)
            throw new ConversionException(Loc.T("Файл слишком большой для этого преобразования (больше 10 МБ)."));
        var folder = SafeFiles.Folder(task.Folder, input);
        Log.Info($"{task.Operation}: {input}");
        var source = LibreOfficeHandler.DecodeText(await File.ReadAllBytesAsync(input, token),
            CultureInfo.CurrentCulture.TextInfo.ANSICodePage);
        var extension = "." + task.Operation[(task.Operation.IndexOf('-') + 1)..];
        var title = Path.GetFileNameWithoutExtension(input);
        var work = Workspace.Create("doc");
        try
        {
            var made = Path.Combine(work.FullName, "result" + extension);
            try
            {
                if (NeedsTool(task.Operation))
                {
                    // Картинки копируются под новыми именами: LibreOffice не видит других файлов пользователя.
                    var number = 0;
                    string? Picture(string address)
                    {
                        if (LocalPicture(Path.GetDirectoryName(input)!, address) is not { } file) return null;
                        var name = $"picture{++number}.{FileHandlers.Extension(file)}";
                        File.Copy(file, Path.Combine(work.FullName, name));
                        return name;
                    }
                    // Чужой HTML не открывается в LibreOffice напрямую: из него берётся только содержимое, без
                    // стилей, скриптов и ссылок на внешние ресурсы.
                    if (task.Operation.StartsWith("html-", StringComparison.Ordinal)) source = Markdown.FromHtml(source);
                    var page = Path.Combine(work.FullName, "input.html");
                    File.WriteAllText(page, Markdown.ToHtmlDocument(source, title, Picture, token), new UTF8Encoding(false));
                    var filter = task.Operation switch
                    {
                        "md-pdf" or "html-pdf" => "pdf:writer_pdf_Export",
                        "md-docx" or "html-docx" => "docx:MS Word 2007 XML",
                        _ => "odt:writer8",
                    };
                    made = await LibreOfficeHandler.ConvertAsync(tool, work.FullName, page, filter,
                        "HTML (StarWriter)", extension[1..], token);
                }
                else
                {
                    var result = task.Operation switch
                    {
                        "md-html" => Markdown.ToHtmlDocument(source, title, token: token),
                        "md-txt" => Markdown.ToPlainText(source, token),
                        "html-md" => Markdown.FromHtml(source),
                        _ => Markdown.ToPlainText(Markdown.FromHtml(source)),
                    };
                    File.WriteAllText(made, result, new UTF8Encoding(extension == ".txt"));
                }
            }
            catch (RegexMatchTimeoutException)
            {
                throw new ConversionException(Loc.T("Разметка файла слишком сложная для разбора."));
            }
            token.ThrowIfCancellationRequested();
            return SafeFiles.Publish(made, folder, task.Name ?? SafeFiles.Stem(title, "document"), extension);
        }
        finally { SafeFiles.TryDelete(work.FullName); }
    }
}

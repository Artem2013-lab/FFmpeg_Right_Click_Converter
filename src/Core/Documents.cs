using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace FFmpegConverter;

public enum DocumentFamily { Text, Spreadsheet, Presentation, Pdf }

/// <summary>Документы через установленный LibreOffice. Предлагаются только проверяемые сочетания форматов.</summary>
public sealed class LibreOfficeHandler : IFileHandler
{
    private static readonly Dictionary<string, DocumentFamily> Inputs = new()
    {
        ["docx"] = DocumentFamily.Text, ["doc"] = DocumentFamily.Text, ["odt"] = DocumentFamily.Text,
        ["rtf"] = DocumentFamily.Text, ["txt"] = DocumentFamily.Text,
        ["xlsx"] = DocumentFamily.Spreadsheet, ["xls"] = DocumentFamily.Spreadsheet, ["ods"] = DocumentFamily.Spreadsheet,
        ["pptx"] = DocumentFamily.Presentation, ["ppt"] = DocumentFamily.Presentation, ["odp"] = DocumentFamily.Presentation,
        ["pdf"] = DocumentFamily.Pdf,
    };

    private sealed record Target(FileOperation Operation, DocumentFamily Family, string Extension, string Filter);

    private static Target Make(string id, string title, DocumentFamily family, string extension, string filter) =>
        new(new(id, title, FileCategory.Document), family, extension, filter);

    private static readonly Target[] Targets =
    [
        Make("doc-pdf", "Конвертировать в PDF", DocumentFamily.Text, "pdf", "pdf:writer_pdf_Export"),
        Make("doc-docx", "Конвертировать в DOCX", DocumentFamily.Text, "docx", "docx:MS Word 2007 XML"),
        Make("doc-odt", "Конвертировать в ODT", DocumentFamily.Text, "odt", "odt:writer8"),
        Make("doc-rtf", "Конвертировать в RTF", DocumentFamily.Text, "rtf", "rtf:Rich Text Format"),
        Make("doc-txt", "Конвертировать в TXT", DocumentFamily.Text, "txt", "txt:Text (encoded):UTF8"),
        Make("calc-pdf", "Конвертировать в PDF", DocumentFamily.Spreadsheet, "pdf", "pdf:calc_pdf_Export"),
        Make("calc-xlsx", "Конвертировать в XLSX", DocumentFamily.Spreadsheet, "xlsx", "xlsx:Calc MS Excel 2007 XML"),
        Make("calc-ods", "Конвертировать в ODS", DocumentFamily.Spreadsheet, "ods", "ods:calc8"),
        Make("imp-pdf", "Конвертировать в PDF", DocumentFamily.Presentation, "pdf", "pdf:impress_pdf_Export"),
        Make("imp-pptx", "Конвертировать в PPTX", DocumentFamily.Presentation, "pptx", "pptx:Impress MS PowerPoint 2007 XML"),
        Make("imp-odp", "Конвертировать в ODP", DocumentFamily.Presentation, "odp", "odp:impress8"),
        Make("pdf-docx", "Конвертировать в DOCX (вёрстка может измениться)", DocumentFamily.Pdf, "docx", "docx:MS Word 2007 XML"),
        // Прямой экспорт PDF → TXT в LibreOffice даёт пустой файл: PDF открывается в Draw, а текст читается из ODG.
        Make("pdf-txt", "Извлечь текст в TXT", DocumentFamily.Pdf, "txt", "odg:draw8"),
    ];

    public static IEnumerable<FileOperation> AllOperations => Targets.Select(t => t.Operation);
    public FileCategory Category => FileCategory.Document;
    public ToolId Tool => ToolId.LibreOffice;
    public IReadOnlyList<string> Extensions { get; } = [.. Inputs.Keys];

    public IReadOnlyList<FileOperation> OperationsFor(string path)
    {
        var extension = FileHandlers.Extension(path);
        if (!Inputs.TryGetValue(extension, out var family)) return [];
        return Targets.Where(t => t.Family == family && t.Extension != extension).Select(t => t.Operation).ToList();
    }

    /// <summary>Отдельный профиль на каждый запуск: макросы и обновление внешних ссылок отключены.</summary>
    public static string ProfileSettings()
    {
        static string Item(string path, string name, string value) =>
            $"<item oor:path=\"{path}\"><prop oor:name=\"{name}\" oor:op=\"fuse\"><value>{value}</value></prop></item>\n";
        const string Security = "/org.openoffice.Office.Common/Security/Scripting";
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n"
            + "<oor:items xmlns:oor=\"http://openoffice.org/2001/registry\">\n"
            + Item(Security, "MacroSecurityLevel", "3")
            + Item(Security, "DisableMacrosExecution", "true")
            + Item(Security, "DisableActiveContent", "true")
            + Item(Security, "BlockUntrustedRefererLinks", "true")
            + Item("/org.openoffice.Office.Writer/Content/Update", "Link", "0")
            + Item("/org.openoffice.Office.Calc/Content/Update", "Link", "1")
            // Мёртвый прокси: даже если фильтр проигнорирует запрет, HTTP-запрос не уйдёт в сеть.
            + Item("/org.openoffice.Inet/Settings", "ooInetProxyType", "2")
            + Item("/org.openoffice.Inet/Settings", "ooInetHTTPProxyName", "127.0.0.1")
            + Item("/org.openoffice.Inet/Settings", "ooInetHTTPProxyPort", "9")
            + Item("/org.openoffice.Inet/Settings", "ooInetHTTPSProxyName", "127.0.0.1")
            + Item("/org.openoffice.Inet/Settings", "ooInetHTTPSProxyPort", "9")
            + Item("/org.openoffice.Inet/Settings", "ooInetNoProxy", "")
            + "</oor:items>\n";
    }

    public static List<string> Arguments(string profile, string operationId, string outputFolder, string input)
    {
        var target = Targets.First(t => t.Operation.Id == operationId);
        var arguments = new List<string>
        {
            "-env:UserInstallation=" + new Uri(profile).AbsoluteUri,
            "--headless", "--invisible", "--nologo", "--nodefault", "--norestore", "--nolockcheck",
        };
        var infilter = operationId switch
        {
            "pdf-docx" => "writer_pdf_import",
            "pdf-txt" => "draw_pdf_import",
            _ => FileHandlers.Extension(input) == "txt" ? "Text (encoded):UTF8" : null,
        };
        if (infilter is not null) arguments.Add("--infilter=" + infilter);
        arguments.AddRange(["--convert-to", target.Filter, "--outdir", outputFolder, input]);
        return arguments;
    }

    private const long MaximumTextBytes = 20L * 1024 * 1024;

    /// <summary>
    /// Текстовый файл в любой из обычных кодировок. LibreOffice без подсказки принимает их за латиницу,
    /// поэтому ему всегда передаётся копия в UTF-8.
    /// </summary>
    public static string DecodeText(byte[] bytes, int ansiCodePage)
    {
        if (bytes is [0xEF, 0xBB, 0xBF, ..]) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
        catch (DecoderFallbackException) { }

        // Кириллица Windows-1251: большинство букв — старшие байты. В польском и западном тексте их мало.
        var high = bytes.Count(b => b >= 0xC0);
        var latin = bytes.Count(b => b is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z');
        var page = high > latin ? 1251 : ansiCodePage;
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(page) ?? Encoding.Latin1;
        return encoding.GetString(bytes);
    }

    /// <summary>Текст PDF из ODG: блоки упорядочиваются по странице, сверху вниз и слева направо.</summary>
    public static string DrawingText(string odg)
    {
        XNamespace draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
        XNamespace svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
        XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

        using var zip = ZipFile.OpenRead(odg);
        var entry = zip.GetEntry("content.xml");
        if (entry is null || entry.Length > 200L * 1024 * 1024)
            throw new ConversionException(Loc.T("LibreOffice не смог преобразовать документ. Он может быть повреждён или защищён паролем."));
        using var stream = entry.Open();
        var document = XDocument.Load(stream); // DTD запрещён по умолчанию

        static void Append(StringBuilder result, XElement element, XNamespace text)
        {
            foreach (var node in element.Nodes())
                if (node is XText value) result.Append(value.Value);
                else if (node is XElement child)
                {
                    if (child.Name == text + "s") result.Append(' ', Math.Clamp((int?)child.Attribute(text + "c") ?? 1, 1, 1000));
                    else if (child.Name == text + "tab") result.Append('\t');
                    else if (child.Name == text + "line-break") result.Append('\n');
                    else Append(result, child, text);
                }
        }

        double Position(XElement? element, string name)
        {
            var value = (string?)element?.Attribute(svg + name) ?? "";
            var number = new string(value.TakeWhile(c => char.IsAsciiDigit(c) || c is '.' or '-').ToArray());
            return double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;
        }

        var pages = new List<string>();
        foreach (var page in document.Descendants(draw + "page"))
        {
            var blocks = new List<(double Y, double X, string Text)>();
            foreach (var paragraphs in page.Descendants(text + "p").GroupBy(p => p.Parent!))
            {
                var box = paragraphs.Key.AncestorsAndSelf().FirstOrDefault(a => a.Attribute(svg + "y") is not null);
                var content = new StringBuilder();
                foreach (var paragraph in paragraphs)
                {
                    if (content.Length > 0) content.Append('\n');
                    Append(content, paragraph, text);
                }
                if (content.Length > 0) blocks.Add((Position(box, "y"), Position(box, "x"), content.ToString()));
            }
            var lines = new List<List<(double Y, double X, string Text)>>();
            foreach (var block in blocks.OrderBy(b => b.Y))
                // Куски одной строки отличаются по высоте на доли миллиметра.
                if (lines.Count > 0 && block.Y - lines[^1][0].Y < 0.15) lines[^1].Add(block);
                else lines.Add([block]);
            pages.Add(string.Join('\n', lines.Select(l => string.Join(' ', l.OrderBy(b => b.X).Select(b => b.Text)))));
        }
        return string.Join("\n\n", pages).Trim();
    }

    public async Task<string> RunAsync(ToolStatus tool, ToolTask task, IProgress<double>? progress, CancellationToken token)
    {
        var input = Path.GetFullPath(task.Inputs[0]);
        if (!File.Exists(input)) throw new ConversionException(Loc.T("Файл не найден: ") + input);
        if (OperationsFor(input).All(o => o.Id != task.Operation))
            throw new ConversionException(Loc.T("LibreOffice не может выполнить это преобразование."));
        var target = Targets.First(t => t.Operation.Id == task.Operation);
        var folder = SafeFiles.Folder(task.Folder, input);
        var work = Workspace.Create("doc");
        try
        {
            var profile = Path.Combine(work.FullName, "profile");
            Directory.CreateDirectory(Path.Combine(profile, "user"));
            File.WriteAllText(Path.Combine(profile, "user", "registrymodifications.xcu"), ProfileSettings());
            // Копия под нейтральным именем: оригинал не открывается и не блокируется.
            var copy = Path.Combine(work.FullName, "input." + FileHandlers.Extension(input));
            if (FileHandlers.Extension(input) == "txt")
            {
                if (new FileInfo(input).Length > MaximumTextBytes)
                    throw new ConversionException(Loc.T("Текстовый файл слишком большой (больше 20 МБ)."));
                File.WriteAllText(copy, DecodeText(await File.ReadAllBytesAsync(input, token),
                    CultureInfo.CurrentCulture.TextInfo.ANSICodePage), new UTF8Encoding(true));
            }
            else
            {
                File.Copy(input, copy);
                File.SetAttributes(copy, FileAttributes.Normal);
            }
            var output = Path.Combine(work.FullName, "out");
            var result = await SafeFiles.RunAsync(tool.Path!, Arguments(profile, task.Operation, output, copy),
                token, TimeSpan.FromMinutes(5));
            var made = Path.Combine(output, "input." + (task.Operation == "pdf-txt" ? "odg" : target.Extension));
            // LibreOffice часто возвращает 0 даже при неудаче: проверяется сам результат.
            if (result.ExitCode != 0 || !File.Exists(made) || new FileInfo(made).Length == 0)
                throw new ConversionException(Loc.T("LibreOffice не смог преобразовать документ. Он может быть повреждён или защищён паролем.")
                    + (result.Error.Trim() is { Length: > 0 } text ? "\n" + text : ""));
            token.ThrowIfCancellationRequested();
            if (task.Operation == "pdf-txt")
            {
                var content = DrawingText(made);
                if (content.Length == 0)
                    throw new ConversionException(Loc.T("В PDF нет текстового слоя (например, это скан). Распознавание текста не выполняется."));
                made = Path.Combine(output, "input.txt");
                File.WriteAllText(made, content + Environment.NewLine, new UTF8Encoding(true));
            }
            return SafeFiles.Publish(made, folder,
                task.Name ?? SafeFiles.Stem(Path.GetFileNameWithoutExtension(input), "document"), "." + target.Extension);
        }
        finally { SafeFiles.TryDelete(work.FullName); }
    }
}

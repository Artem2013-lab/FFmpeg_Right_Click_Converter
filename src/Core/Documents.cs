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
        // Markdown получается из HTML (документы), из ODG (PDF) или прямо из текста.
        Make("doc-md", "Конвертировать в Markdown", DocumentFamily.Text, "md", "html:HTML (StarWriter)"),
        Make("txt-md", "Конвертировать в Markdown", DocumentFamily.Text, "md", ""),
        Make("txt-html", "Конвертировать в HTML", DocumentFamily.Text, "html", ""),
        Make("pdf-md", "Извлечь текст в Markdown", DocumentFamily.Pdf, "md", "odg:draw8"),
    ];

    public static IEnumerable<FileOperation> AllOperations => Targets.Select(t => t.Operation);
    public FileCategory Category => FileCategory.Document;
    public ToolId Tool => ToolId.LibreOffice;
    public IReadOnlyList<string> Extensions { get; } = [.. Inputs.Keys];

    public IReadOnlyList<FileOperation> OperationsFor(string path)
    {
        var extension = FileHandlers.Extension(path);
        if (!Inputs.TryGetValue(extension, out var family)) return [];
        return Targets.Where(t => t.Family == family && t.Extension != extension
            && (t.Operation.Id is not ("txt-md" or "txt-html") || extension == "txt") && (t.Operation.Id != "doc-md" || extension != "txt"))
            .Select(t => t.Operation).ToList();
    }

    public bool NeedsTool(string operationId) => operationId is not ("txt-md" or "txt-html");

    public IReadOnlyList<string> WarningsFor(ToolTask task) => task.Operation switch
    {
        "doc-md" => [Loc.T("Markdown не хранит шрифты, цвета и разметку страницы; картинки будут пропущены.")],
        "pdf-md" => [Loc.T("В PDF нет разметки: заголовки, списки и абзацы восстанавливаются приблизительно, таблицы и картинки не сохраняются.")],
        "doc-txt" when FileHandlers.Extension(task.Inputs[0]) != "txt" => [Loc.T("В обычном тексте не сохраняется оформление и картинки.")],
        "pdf-txt" => [Loc.T("В обычном тексте не сохраняется оформление и картинки.")],
        "pdf-docx" => [Loc.T("PDF не хранит структуру документа: вёрстка может измениться.")],
        _ => [],
    };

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
            "pdf-txt" or "pdf-md" => "draw_pdf_import",
            _ => FileHandlers.Extension(input) == "txt" ? "Text (encoded):UTF8" : null,
        };
        if (infilter is not null) arguments.Add("--infilter=" + infilter);
        arguments.AddRange(["--convert-to", target.Filter, "--outdir", outputFolder, input]);
        return arguments;
    }

    /// <summary>
    /// Один запуск LibreOffice с новым защищённым профилем внутри рабочей папки.
    /// </summary>
    /// <returns>Созданный файл; при неудаче — исключение.</returns>
    public static async Task<string> ConvertAsync(ToolStatus tool, string work, string input, string filter,
        string? infilter, string extension, CancellationToken token)
    {
        var profile = Path.Combine(work, "profile");
        Directory.CreateDirectory(Path.Combine(profile, "user"));
        File.WriteAllText(Path.Combine(profile, "user", "registrymodifications.xcu"), ProfileSettings());
        var output = Path.Combine(work, "out");
        var arguments = new List<string>
        {
            "-env:UserInstallation=" + new Uri(profile).AbsoluteUri,
            "--headless", "--invisible", "--nologo", "--nodefault", "--norestore", "--nolockcheck",
        };
        if (infilter is not null) arguments.Add("--infilter=" + infilter);
        arguments.AddRange(["--convert-to", filter, "--outdir", output, input]);
        var result = await SafeFiles.RunAsync(tool.Path!, arguments, token, TimeSpan.FromMinutes(5));
        var made = Path.Combine(output, Path.GetFileNameWithoutExtension(input) + "." + extension);
        if (result.ExitCode != 0 || !File.Exists(made) || new FileInfo(made).Length == 0) throw Failed(result.Error);
        return made;
    }

    private static ConversionException Failed(string error) =>
        new(Loc.T("LibreOffice не смог преобразовать документ. Он может быть повреждён или защищён паролем.")
            + (error.Trim() is { Length: > 0 } text ? "\n" + text : ""));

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

    private sealed record DrawingLine(double Y, string Text, double Size);

    /// <summary>Строки PDF из ODG: блоки упорядочиваются по странице, сверху вниз и слева направо.</summary>
    private static List<List<DrawingLine>> DrawingPages(string odg)
    {
        XNamespace draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
        XNamespace svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
        XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";

        using var zip = ZipFile.OpenRead(odg);
        var entry = zip.GetEntry("content.xml");
        if (entry is null || entry.Length > 200L * 1024 * 1024) throw Failed("");
        using var stream = entry.Open();
        var document = XDocument.Load(stream); // DTD запрещён по умолчанию

        static double Number(string value)
        {
            var number = new string(value.TakeWhile(c => char.IsAsciiDigit(c) || c is '.' or '-').ToArray());
            return double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;
        }

        // Кегль по имени стиля: по нему угадываются заголовки.
        var sizes = document.Descendants(style + "style")
            .Select(s => (Name: (string?)s.Attribute(style + "name") ?? "",
                Size: Number((string?)s.Element(style + "text-properties")?.Attribute(fo + "font-size") ?? "")))
            .Where(s => s.Size > 0).GroupBy(s => s.Name).ToDictionary(g => g.Key, g => g.First().Size);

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

        var pages = new List<List<DrawingLine>>();
        foreach (var page in document.Descendants(draw + "page"))
        {
            var blocks = new List<(double Y, double X, string Text, double Size)>();
            foreach (var paragraphs in page.Descendants(text + "p").GroupBy(p => p.Parent!))
            {
                var box = paragraphs.Key.AncestorsAndSelf().FirstOrDefault(a => a.Attribute(svg + "y") is not null);
                var content = new StringBuilder();
                double size = 0;
                foreach (var paragraph in paragraphs)
                {
                    if (content.Length > 0) content.Append('\n');
                    Append(content, paragraph, text);
                    foreach (var element in paragraph.DescendantsAndSelf())
                        if ((string?)element.Attribute(text + "style-name") is { } name && sizes.TryGetValue(name, out var found))
                            size = Math.Max(size, found);
                }
                if (content.Length > 0)
                    blocks.Add((Number((string?)box?.Attribute(svg + "y") ?? ""), Number((string?)box?.Attribute(svg + "x") ?? ""),
                        content.ToString(), size));
            }
            var lines = new List<List<(double Y, double X, string Text, double Size)>>();
            foreach (var block in blocks.OrderBy(b => b.Y))
                // Куски одной строки отличаются по высоте на доли миллиметра.
                if (lines.Count > 0 && block.Y - lines[^1][0].Y < 0.15) lines[^1].Add(block);
                else lines.Add([block]);
            pages.Add(lines.Select(l => new DrawingLine(l[0].Y,
                string.Join(' ', l.OrderBy(b => b.X).Select(b => b.Text)), l.Max(b => b.Size))).ToList());
        }
        return pages;
    }

    public static string DrawingText(string odg) =>
        string.Join("\n\n", DrawingPages(odg).Select(page => string.Join('\n', page.Select(l => l.Text)))).Trim();

    /// <summary>Markdown из PDF: крупные строки — заголовки, маркеры — списки, соседние строки — один абзац.</summary>
    public static string DrawingMarkdown(string odg)
    {
        var pages = DrawingPages(odg);
        var body = pages.SelectMany(p => p).Where(l => l.Size > 0).GroupBy(l => l.Size)
            .OrderByDescending(g => g.Sum(l => l.Text.Length)).Select(g => g.Key).FirstOrDefault();
        var blocks = new List<string>();
        foreach (var page in pages)
        {
            DrawingLine? previous = null;
            foreach (var line in page)
            {
                var content = line.Text.Trim();
                if (content.Length == 0) continue;
                var level = body <= 0 || content.Length > 150 ? 0
                    : line.Size >= body * 1.6 ? 1 : line.Size >= body * 1.3 ? 2 : line.Size >= body * 1.1 ? 3 : 0;
                var bullet = content[0] is '•' or '●' or '◦' or '▪' or '‣';
                if (level > 0) blocks.Add(new string('#', level) + " " + Markdown.FromText(content).Trim().TrimStart('#', ' '));
                else if (bullet) blocks.Add("- " + Markdown.FromText(content[1..].Trim()).Trim());
                else if (previous is not null && blocks.Count > 0 && blocks[^1][0] != '#'
                    && Math.Abs(previous.Size - line.Size) < 0.1 && line.Y - previous.Y < Math.Max(line.Size, 8) * 0.0353 * 1.7
                    && !char.IsDigit(content[0]))
                    blocks[^1] += " " + Markdown.FromText(content).Trim();
                else blocks.Add(Markdown.FromText(content).Trim());
                previous = level == 0 ? line : null;
            }
        }
        var result = new StringBuilder();
        for (var i = 0; i < blocks.Count; i++)
        {
            if (i > 0) result.Append(blocks[i].StartsWith("- ") && blocks[i - 1].StartsWith("- ") ? "\n" : "\n\n");
            result.Append(blocks[i]);
        }
        return result.ToString();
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
            // Копия под нейтральным именем: оригинал не открывается и не блокируется.
            var copy = Path.Combine(work.FullName, "input." + FileHandlers.Extension(input));
            string? decoded = null;
            if (FileHandlers.Extension(input) == "txt")
            {
                if (new FileInfo(input).Length > MaximumTextBytes)
                    throw new ConversionException(Loc.T("Текстовый файл слишком большой (больше 20 МБ)."));
                decoded = DecodeText(await File.ReadAllBytesAsync(input, token), CultureInfo.CurrentCulture.TextInfo.ANSICodePage);
                File.WriteAllText(copy, decoded, new UTF8Encoding(true));
            }
            else
            {
                File.Copy(input, copy);
                File.SetAttributes(copy, FileAttributes.Normal);
            }
            string made;
            if (task.Operation == "txt-md")
            {
                made = Path.Combine(work.FullName, "result.md");
                File.WriteAllText(made, Markdown.FromText(decoded!), new UTF8Encoding(false));
            }
            else if (task.Operation == "txt-html")
            {
                made = Path.Combine(work.FullName, "result.html");
                File.WriteAllText(made, Markdown.TextToHtmlDocument(decoded!, Path.GetFileNameWithoutExtension(input)),
                    new UTF8Encoding(false));
            }
            else
            {
                var infilter = task.Operation switch
                {
                    "pdf-docx" => "writer_pdf_import",
                    "pdf-txt" or "pdf-md" => "draw_pdf_import",
                    _ => decoded is not null ? "Text (encoded):UTF8" : null,
                };
                var extension = target.Filter[..target.Filter.IndexOf(':')];
                made = await ConvertAsync(tool, work.FullName, copy, target.Filter, infilter, extension, token);
                token.ThrowIfCancellationRequested();
                if (task.Operation is "pdf-txt" or "pdf-md")
                {
                    var content = task.Operation == "pdf-txt" ? DrawingText(made) : DrawingMarkdown(made);
                    if (content.Length == 0)
                        throw new ConversionException(Loc.T("В PDF нет текстового слоя (например, это скан). Распознавание текста не выполняется."));
                    made = Path.Combine(work.FullName, "result." + target.Extension);
                    File.WriteAllText(made, content + Environment.NewLine, new UTF8Encoding(task.Operation == "pdf-txt"));
                }
                else if (task.Operation == "doc-md")
                {
                    var content = Markdown.FromHtml(await File.ReadAllTextAsync(made, token));
                    made = Path.Combine(work.FullName, "result.md");
                    File.WriteAllText(made, content, new UTF8Encoding(false));
                }
            }
            token.ThrowIfCancellationRequested();
            return SafeFiles.Publish(made, folder,
                task.Name ?? SafeFiles.Stem(Path.GetFileNameWithoutExtension(input), "document"), "." + target.Extension);
        }
        finally { SafeFiles.TryDelete(work.FullName); }
    }
}

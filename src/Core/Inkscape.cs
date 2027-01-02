using System.Globalization;
using System.Xml.Linq;

namespace FFmpegConverter;

/// <summary>
/// SVG → растровые и векторные форматы и векторизация PNG/JPG → SVG. Основной инструмент — Inkscape;
/// без него растровые форматы делает FFmpeg со встроенной поддержкой SVG.
/// </summary>
public sealed class InkscapeHandler : IFileHandler
{
    public static readonly FileOperation ToPng = new("svg-png", "Конвертировать в PNG", FileCategory.Svg);
    public static readonly FileOperation Trace = new("img-svg", "Векторизовать в SVG (трассировка)", FileCategory.Svg);
    private static FileOperation Svg(string format, string title) => new("svg-" + format, title, FileCategory.Svg);
    public static readonly FileOperation[] SvgOperations =
    [
        ToPng, Svg("jpg", "Конвертировать в JPG"), Svg("webp", "Конвертировать в WEBP"), Svg("bmp", "Конвертировать в BMP"),
        Svg("ico", "Конвертировать в ICO"), Svg("tiff", "Конвертировать в TIFF"),
        Svg("pdf", "Конвертировать в PDF"), Svg("eps", "Конвертировать в EPS"),
    ];
    private static readonly string[] VectorTargets = ["svg-pdf", "svg-eps"];
    public static readonly int[] IconSizes = [16, 24, 32, 48, 64, 128, 256];

    public static IReadOnlyList<FileOperation> AvailableSvgOperations(bool inkscape, bool ffmpeg) =>
        SvgOperations.Where(o => VectorTargets.Contains(o.Id) ? inkscape : ffmpeg || inkscape && o.Id == ToPng.Id).ToList();

    public static bool IsRaster(string operationId) => operationId.StartsWith("svg-") && !VectorTargets.Contains(operationId);

    public bool NeedsTool(string operationId) => operationId == Trace.Id || VectorTargets.Contains(operationId);

    public IReadOnlyList<string> WarningsFor(ToolTask task)
    {
        if (task.Operation == Trace.Id) return [];
        var warnings = new List<string>();
        if (task.Operation is "svg-jpg" or "svg-bmp")
            warnings.Add(Loc.T("{0} здесь сохраняется без прозрачности: прозрачные области станут белыми.",
                task.Operation[4..].ToUpperInvariant()));
        if (task.Operation == "svg-eps") warnings.Add(Loc.T("EPS не поддерживает полупрозрачность: такие области могут измениться."));
        try { warnings.AddRange(Inspect(task.Inputs[0])); }
        catch (Exception e) when (e is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            Log.Error("Не удалось проверить SVG", e); // причину покажет сама конвертация
        }
        return warnings;
    }

    /// <summary>Что в этом SVG может не воспроизвестись.</summary>
    public static List<string> Inspect(string path)
    {
        var found = new List<string>();
        if (new FileInfo(path).Length > 20L * 1024 * 1024) return found;
        var elements = Read(path).Descendants().ToList();
        var unsupported = elements.Select(e => e.Name.LocalName)
            .Where(n => n is "script" or "foreignObject" or "animate" or "animateTransform" or "animateMotion" or "video" or "audio")
            .Distinct().ToList();
        if (unsupported.Count > 0)
            found.Add(Loc.T("Элементы SVG могут не отобразиться: {0}.", string.Join(", ", unsupported)));
        if (elements.Where(e => e.Name.LocalName is "image" or "use").SelectMany(e => e.Attributes())
            .Any(a => a.Name.LocalName == "href" && !a.Value.StartsWith('#') && !a.Value.StartsWith("data:", StringComparison.OrdinalIgnoreCase)))
            found.Add(Loc.T("Внешние файлы, на которые ссылается SVG, не загружаются."));
        return found;
    }

    /// <summary>Читает SVG как XML без внешних ресурсов (сущности самого файла разрешены с ограничением).</summary>
    private static XDocument Read(string path)
    {
        var settings = new System.Xml.XmlReaderSettings
        {
            DtdProcessing = System.Xml.DtdProcessing.Parse, XmlResolver = null, MaxCharactersFromEntities = 10_000_000,
        };
        using var reader = System.Xml.XmlReader.Create(path, settings);
        return XDocument.Load(reader);
    }

    public static readonly string[] TraceExtensions = ["png", "jpg", "jpeg"];
    /// <summary>Трассировка из командной строки (действие object-trace) появилась в Inkscape 1.4.</summary>
    public static readonly Version TraceVersion = new(1, 4);

    public FileCategory Category => FileCategory.Svg;
    public ToolId Tool => ToolId.Inkscape;
    public IReadOnlyList<string> Extensions => MediaInfo.VectorExtensions;

    public IReadOnlyList<FileOperation> OperationsFor(string path)
    {
        var extension = FileHandlers.Extension(path);
        return extension == "svg" ? SvgOperations : TraceExtensions.Contains(extension) ? [Trace] : [];
    }

    public static bool CanTrace(ToolStatus? tool) => tool?.Found == true && tool.Version >= TraceVersion;

    public static List<string> PngArguments(ToolTask task, string output, string input)
    {
        var arguments = new List<string> { "--export-type=png", "--export-filename=" + output };
        if (task.Width is int width)
        {
            if (width is < 16 or > 16384) throw new ConversionException(Loc.T("Ширина должна быть от 16 до 16384."));
            arguments.Add("--export-width=" + width.ToString(CultureInfo.InvariantCulture));
        }
        arguments.Add(input);
        return arguments;
    }

    /// <summary>Имена файлов внутри команды действий относительные: «;» в пути временной папки не помешает.</summary>
    public static List<string> TraceArguments(ToolTask task, string output, string input)
    {
        if (task.Colors is < 2 or > 64 || task.Speckles is < 0 or > 1000)
            throw new ConversionException(Loc.T("Настройки некорректны."));
        var trace = string.Create(CultureInfo.InvariantCulture,
            $"object-trace:{task.Colors},{Bool(task.Smooth)},true,{Bool(task.RemoveBackground)},{task.Speckles},1.0,0.2");
        return [$"--actions=select-all;{trace};export-filename:{output};export-plain-svg;export-do", input];
    }

    private static string Bool(bool value) => value ? "true" : "false";

    /// <summary>Убирает из результата исходную картинку и проверяет, что контуры действительно появились.</summary>
    public static void KeepOnlyVectors(string file)
    {
        var document = XDocument.Load(file);
        document.Descendants().Where(e => e.Name.LocalName == "image").ToList().ForEach(e => e.Remove());
        if (!document.Descendants().Any(e => e.Name.LocalName == "path"))
            throw new ConversionException(Loc.T("Inkscape не построил контуры. Попробуйте другие настройки трассировки."));
        document.Save(file);
    }

    public async Task<string> RunAsync(ToolStatus tool, ToolTask task, IProgress<double>? progress, CancellationToken token)
    {
        var input = Path.GetFullPath(task.Inputs[0]);
        if (!File.Exists(input)) throw new ConversionException(Loc.T("Файл не найден: ") + input);
        if (OperationsFor(input).All(o => o.Id != task.Operation))
            throw new ConversionException(Loc.T("Операция не подходит для этого файла."));
        var trace = task.Operation == Trace.Id;
        if (trace && !CanTrace(tool))
            throw new ConversionException(Loc.T("Для векторизации нужен Inkscape {0} или новее.", TraceVersion));
        if (VectorTargets.Contains(task.Operation) && !tool.Found)
            throw new ConversionException(Loc.T("{0} не найден. Откройте «Настройки» → «Инструменты».", "Inkscape"));
        var extension = trace ? ".svg" : "." + task.Operation[4..];
        var needsFfmpeg = !trace && !VectorTargets.Contains(task.Operation) && (task.Operation != ToPng.Id || !tool.Found);
        if (needsFfmpeg && task.FfmpegPath is null)
            throw new ConversionException(Loc.T("Для этого формата нужен FFmpeg. Откройте «Настройки» → «Инструменты»."));
        if (!trace && FileHandlers.Extension(input) == "svg")
        {
            // Inkscape на повреждённом файле может «успешно» создать пустую картинку.
            try
            {
                if (Read(input).Root?.Name.LocalName != "svg") throw new System.Xml.XmlException();
            }
            catch (System.Xml.XmlException)
            {
                throw new ConversionException(Loc.T("SVG повреждён или это не SVG."));
            }
        }
        var folder = SafeFiles.Folder(task.Folder, input);
        var work = Workspace.Create("svg");
        try
        {
            // Копия в пустой папке: относительные ссылки из SVG не дотянутся до соседних файлов.
            var copy = "input." + FileHandlers.Extension(input);
            File.Copy(input, Path.Combine(work.FullName, copy));
            var output = Path.Combine(work.FullName, "output" + extension);

            async Task Run(string program, IEnumerable<string> arguments, string made, string name)
            {
                var result = await SafeFiles.RunAsync(program, arguments, token, TimeSpan.FromMinutes(10),
                    workingDirectory: work.FullName);
                if (result.ExitCode != 0 || !File.Exists(made) || new FileInfo(made).Length == 0)
                    throw new ConversionException(Loc.T("{0} не создал результат.", name) + "\n" + result.Error.Trim());
                if (result.Error.Trim().Length > 0) Log.Info(name + ": " + result.Error.Trim());
            }

            if (trace)
            {
                await Run(tool.Path!, TraceArguments(task, "output.svg", copy), output, "Inkscape");
                KeepOnlyVectors(output);
            }
            else if (VectorTargets.Contains(task.Operation))
                // Вектор остаётся вектором: без промежуточной растеризации.
                await Run(tool.Path!, ["--export-type=" + extension[1..], "--export-filename=output" + extension, copy], output, "Inkscape");
            else
            {
                var render = Path.Combine(work.FullName, "render.png");
                var width = task.Width ?? (task.Operation == "svg-ico" ? 512 : null);
                if (tool.Found)
                    await Run(tool.Path!, PngArguments(task with { Width = width }, "render.png", copy), render, "Inkscape");
                else
                {
                    var arguments = new List<string> { "-nostdin", "-v", "error" };
                    if (width is int w) arguments.AddRange(["-width", w.ToString(CultureInfo.InvariantCulture), "-height", "0", "-keep_ar", "1"]);
                    arguments.AddRange(["-i", copy, "-frames:v", "1", "-update", "1", "render.png"]);
                    await Run(task.FfmpegPath!, arguments, render, "FFmpeg");
                }
                if (task.Operation == ToPng.Id) File.Move(render, output);
                else if (task.Operation == "svg-ico")
                {
                    var images = new List<(int Size, byte[] Png)>();
                    foreach (var size in IconSizes)
                    {
                        var name = $"icon{size}.png";
                        await Run(task.FfmpegPath!, ["-nostdin", "-v", "error", "-i", "render.png", "-vf",
                            $"format=rgba,scale=w={size}:h={size}:force_original_aspect_ratio=decrease:flags=lanczos,pad={size}:{size}:(ow-iw)/2:(oh-ih)/2:color=black@0",
                            "-frames:v", "1", "-update", "1", name], Path.Combine(work.FullName, name), "FFmpeg");
                        images.Add((size, await File.ReadAllBytesAsync(Path.Combine(work.FullName, name), token)));
                    }
                    File.WriteAllBytes(output, Icon(images));
                }
                else
                    await Run(task.FfmpegPath!, RasterArguments(task.Operation, "render.png", "output" + extension), output, "FFmpeg");
            }
            token.ThrowIfCancellationRequested();
            return SafeFiles.Publish(output, folder, task.Name ?? SafeFiles.Stem(Path.GetFileNameWithoutExtension(input), "image"), extension);
        }
        finally { SafeFiles.TryDelete(work.FullName); }
    }

    public static List<string> RasterArguments(string operationId, string input, string output)
    {
        const string white = "format=rgba,split[a][b];[a]drawbox=c=white:replace=1:t=fill[w];[w][b]overlay=format=auto";
        var arguments = new List<string> { "-nostdin", "-v", "error", "-i", input };
        arguments.AddRange(operationId switch
        {
            "svg-jpg" => ["-vf", white, "-q:v", "2", "-pix_fmt", "yuvj444p"],
            "svg-bmp" => ["-vf", white, "-pix_fmt", "bgr24"],
            "svg-webp" => ["-c:v", "libwebp", "-lossless", "1"],
            "svg-tiff" => ["-pix_fmt", "rgba"],
            _ => throw new ConversionException(Loc.T("Операция не подходит для этого файла.")),
        });
        arguments.AddRange(["-frames:v", "1", "-update", "1", output]);
        return arguments;
    }

    /// <summary>Файл ICO: заголовок, таблица размеров и сами картинки в PNG (Windows Vista и новее).</summary>
    public static byte[] Icon(IReadOnlyList<(int Size, byte[] Png)> images)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)images.Count);
        var offset = 6 + 16 * images.Count;
        foreach (var (size, png) in images)
        {
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(png.Length);
            writer.Write(offset);
            offset += png.Length;
        }
        foreach (var (_, png) in images) writer.Write(png);
        writer.Flush();
        return stream.ToArray();
    }
}

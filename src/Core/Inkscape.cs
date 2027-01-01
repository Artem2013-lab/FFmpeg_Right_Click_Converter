using System.Globalization;
using System.Xml.Linq;

namespace FFmpegConverter;

/// <summary>SVG → PNG и векторизация PNG/JPG → SVG через установленный Inkscape.</summary>
public sealed class InkscapeHandler : IFileHandler
{
    public static readonly FileOperation ToPng = new("svg-png", "Конвертировать в PNG", FileCategory.Svg);
    public static readonly FileOperation Trace = new("img-svg", "Векторизовать в SVG (трассировка)", FileCategory.Svg);
    public static readonly string[] TraceExtensions = ["png", "jpg", "jpeg"];
    /// <summary>Трассировка из командной строки (действие object-trace) появилась в Inkscape 1.4.</summary>
    public static readonly Version TraceVersion = new(1, 4);

    public FileCategory Category => FileCategory.Svg;
    public ToolId Tool => ToolId.Inkscape;
    public IReadOnlyList<string> Extensions => MediaInfo.VectorExtensions;

    public IReadOnlyList<FileOperation> OperationsFor(string path)
    {
        var extension = FileHandlers.Extension(path);
        return extension == "svg" ? [ToPng] : TraceExtensions.Contains(extension) ? [Trace] : [];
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
        var folder = SafeFiles.Folder(task.Folder, input);
        var work = Workspace.Create("svg");
        try
        {
            // Копия в пустой папке: относительные ссылки из SVG не дотянутся до соседних файлов.
            var copy = "input." + FileHandlers.Extension(input);
            File.Copy(input, Path.Combine(work.FullName, copy));
            var name = trace ? "output.svg" : "output.png";
            var output = Path.Combine(work.FullName, name);
            var result = await SafeFiles.RunAsync(tool.Path!,
                trace ? TraceArguments(task, name, copy) : PngArguments(task, name, copy),
                token, TimeSpan.FromMinutes(10), workingDirectory: work.FullName);
            if (result.ExitCode != 0 || !File.Exists(output) || new FileInfo(output).Length == 0)
                throw new ConversionException(Loc.T("Inkscape не создал результат.") + "\n" + result.Error.Trim());
            if (trace) KeepOnlyVectors(output);
            token.ThrowIfCancellationRequested();
            return SafeFiles.Publish(output, folder, task.Name ?? SafeFiles.Stem(Path.GetFileNameWithoutExtension(input), "image"),
                trace ? ".svg" : ".png");
        }
        finally { SafeFiles.TryDelete(work.FullName); }
    }
}

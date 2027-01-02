namespace FFmpegConverter;

public sealed record MenuItemModel(string OperationId, string Title);

/// <summary>Один раздел меню Проводника: имя ключа реестра, для чего он показывается, подписи и пункты.</summary>
public sealed record MenuGroup(string Key, string Title, IReadOnlyList<string> Targets, IReadOnlyList<MenuItemModel> Items);

/// <summary>Содержимое контекстного меню на текущем языке — без обращения к реестру, поэтому проверяется тестами.</summary>
public static class MenuModel
{
    /// <summary>Пункт, открывающий главное окно с выбором формата SVG.</summary>
    public const string SvgOptions = "svg-options";
    public static List<MenuGroup> Build(FFmpeg? ffmpeg, IReadOnlyDictionary<ToolId, ToolStatus> tools,
        IReadOnlyCollection<string> disabled, bool shortNames = false)
    {
        var groups = new List<MenuGroup>();
        bool Found(ToolId id) => tools.GetValueOrDefault(id)?.Found == true;
        // «Информация о файле» есть в каждом разделе и всегда последняя.
        void Add(string key, IReadOnlyList<string> targets, IEnumerable<(string Id, string Title)> operations)
        {
            var shown = operations.Append((FileHandlers.Info.Id, FileHandlers.Info.Title))
                .Where(o => !disabled.Contains(o.Item1)).ToList();
            if (shown.Count == 0) return;
            if (!shortNames)
            {
                groups.Add(new(key, "FFmpeg Converter", targets,
                    shown.Select(o => new MenuItemModel(o.Item1, Loc.T(o.Item2))).ToList()));
                return;
            }
            // В короткой подписи есть исходное расширение, поэтому у каждого расширения свой раздел.
            foreach (var source in targets)
                groups.Add(new(key.EndsWith("." + source, StringComparison.Ordinal) ? key : key + "." + source, "FFmpeg Converter",
                    [source], shown.Select(o => new MenuItemModel(o.Item1, ShortTitle(source, o.Item1) ?? Loc.T(o.Item2))).ToList()));
        }

        IEnumerable<(string, string)> Operations(MediaKind kind) => ffmpeg is null ? []
            : Presets.Operations.Where(o => o.Kind == kind && (o.Format is null || Presets.IsAvailable(Presets.Get(o.Format), ffmpeg)))
                .Select(o => (o.Id, o.Title));

        Add("Video", MediaInfo.VideoExtensions, Operations(MediaKind.Video));
        Add("Audio", MediaInfo.AudioExtensions, Operations(MediaKind.Audio));

        if (InkscapeHandler.CanTrace(tools.GetValueOrDefault(ToolId.Inkscape)))
        {
            Add("ImageTrace", InkscapeHandler.TraceExtensions,
                Operations(MediaKind.Image).Append((InkscapeHandler.Trace.Id, InkscapeHandler.Trace.Title)));
            Add("Image", MediaInfo.ImageExtensions.Except(InkscapeHandler.TraceExtensions).ToList(), Operations(MediaKind.Image));
        }
        else
            Add("Image", MediaInfo.ImageExtensions, Operations(MediaKind.Image));

        // SVG: лучше через Inkscape, без него — через FFmpeg с librsvg.
        var rasterWithoutInkscape = ffmpeg?.Decoders.Contains("librsvg") == true;
        var svg = InkscapeHandler.AvailableSvgOperations(Found(ToolId.Inkscape),
            ffmpeg is not null && (Found(ToolId.Inkscape) || rasterWithoutInkscape)).Select(o => (o.Id, o.Title)).ToList();
        if (svg.Count > 0) svg.Add((SvgOptions, "SVG: выбрать формат и размер…"));
        Add("Svg", MediaInfo.VectorExtensions, svg);

        var documents = FileHandlers.All.First(h => h.Category == FileCategory.Document);
        foreach (var extension in documents.Extensions)
            Add("Doc." + extension, [extension],
                documents.OperationsFor("x." + extension)
                    .Where(o => Found(ToolId.LibreOffice) || !documents.NeedsTool(o.Id)).Select(o => (o.Id, o.Title)));

        var markdown = FileHandlers.All.First(h => h.Category == FileCategory.Markdown);
        foreach (var extension in markdown.Extensions)
            Add("Markdown." + extension, [extension], markdown.OperationsFor("x." + extension)
                .Where(o => Found(ToolId.LibreOffice) || !markdown.NeedsTool(o.Id)).Select(o => (o.Id, o.Title)));

        var archives = FileHandlers.All.First(h => h.Category == FileCategory.Archive);
        var canRepack = Found(ToolId.SevenZip) && tools[ToolId.SevenZip].Version >= ExternalTools.SafeSevenZip;
        foreach (var extension in archives.Extensions)
            Add("Archive." + extension, [extension],
                canRepack ? archives.OperationsFor("x." + extension).Select(o => (o.Id, o.Title)) : []);

        return groups;
    }

    /// <summary>«.md → .html»; null — у действия нет одного заранее известного расширения результата.</summary>
    public static string? ShortTitle(string source, string operationId)
    {
        var quick = Presets.Operations.FirstOrDefault(o => o.Id == operationId);
        var target = quick is not null ? quick.Format
            : operationId == InkscapeHandler.Trace.Id ? "svg"
            : operationId == InkscapeHandler.ToPng.Id ? "png"
            : operationId.StartsWith("repack-", StringComparison.Ordinal)
                ? operationId == "repack-targz" ? "tar.gz" : operationId["repack-".Length..]
            : FileHandlers.Operation(operationId) is not null && operationId != FileHandlers.Info.Id
                ? operationId[(operationId.LastIndexOf('-') + 1)..]
            : null;
        if (target is null) return null;
        // Многоточие: действие сначала открывает окно с настройками.
        return $".{source} → .{target}" + (quick?.OpensSettings == true ? "…" : "");
    }
}

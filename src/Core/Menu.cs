namespace FFmpegConverter;

public sealed record MenuItemModel(string OperationId, string Title);

/// <summary>Один раздел меню Проводника: имя ключа реестра, для чего он показывается, подписи и пункты.</summary>
public sealed record MenuGroup(string Key, string Title, IReadOnlyList<string> Targets, IReadOnlyList<MenuItemModel> Items);

/// <summary>Содержимое контекстного меню на текущем языке — без обращения к реестру, поэтому проверяется тестами.</summary>
public static class MenuModel
{
    public static List<MenuGroup> Build(FFmpeg? ffmpeg, IReadOnlyDictionary<ToolId, ToolStatus> tools,
        IReadOnlyCollection<string> disabled)
    {
        var groups = new List<MenuGroup>();
        bool Found(ToolId id) => tools.GetValueOrDefault(id)?.Found == true;
        // «Информация о файле» есть в каждом разделе и всегда последняя.
        void Add(string key, IReadOnlyList<string> targets, IEnumerable<(string Id, string Title)> operations)
        {
            var items = operations.Append((FileHandlers.Info.Id, FileHandlers.Info.Title))
                .Where(o => !disabled.Contains(o.Item1)).Select(o => new MenuItemModel(o.Item1, Loc.T(o.Item2))).ToList();
            if (items.Count > 0) groups.Add(new(key, "FFmpeg Converter", targets, items));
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
        Add("Svg", MediaInfo.VectorExtensions,
            Found(ToolId.Inkscape) ? [(InkscapeHandler.ToPng.Id, InkscapeHandler.ToPng.Title)]
            : ffmpeg?.Decoders.Contains("librsvg") == true ? [("png", "Конвертировать в PNG")] : []);

        var documents = FileHandlers.All.First(h => h.Category == FileCategory.Document);
        foreach (var extension in documents.Extensions)
            Add("Doc." + extension, [extension],
                Found(ToolId.LibreOffice) ? documents.OperationsFor("x." + extension).Select(o => (o.Id, o.Title)) : []);

        var archives = FileHandlers.All.First(h => h.Category == FileCategory.Archive);
        var canRepack = Found(ToolId.SevenZip) && tools[ToolId.SevenZip].Version >= ExternalTools.SafeSevenZip;
        foreach (var extension in archives.Extensions)
            Add("Archive." + extension, [extension],
                canRepack ? archives.OperationsFor("x." + extension).Select(o => (o.Id, o.Title)) : []);
        return groups;
    }
}

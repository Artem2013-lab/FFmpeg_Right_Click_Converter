// Проверки ядра на сгенерированных файлах. Личные файлы не используются.
using System.Security.Cryptography;
using FFmpegConverter;
using FFmpegConverter.App;
using System.Formats.Tar;
using System.IO.Compression;

Console.OutputEncoding = System.Text.Encoding.UTF8;
var passed = 0;
var failures = new List<string>();
void Check(bool ok, string name)
{
    if (ok) passed++;
    else { failures.Add(name); Console.WriteLine("FAIL " + name); }
}

void Refused(Action action, string name)
{
    try { action(); Check(false, name); }
    catch (ConversionException) { Check(true, name); }
}

// Проверки текстов рассчитаны на русский язык.
Loc.SetLanguage("ru");
var ffmpeg = await FFmpeg.LocateAsync(null);
if (ffmpeg is null) { Console.WriteLine("FFmpeg не найден в PATH."); return 2; }
Console.WriteLine(ffmpeg.Version);

var root = Path.Combine(Path.GetTempPath(), "ffc проверка " + Guid.NewGuid().ToString("N")[..6]);
Directory.CreateDirectory(root);
try
{
    async Task<string> Make(string name, params string[] arguments)
    {
        var path = Path.Combine(root, name);
        var result = await FFmpeg.RunAsync(ffmpeg.FfmpegPath, ["-v", "error", .. arguments, path], default);
        if (result.ExitCode != 0) throw new Exception(name + ": " + result.Error);
        return path;
    }
    string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    var subtitles = Path.Combine(root, "s.srt");
    File.WriteAllText(subtitles, "1\n00:00:00,100 --> 00:00:01,500\nПривет\n");
    var video = await Make("моё видео & тест.mkv", "-f", "lavfi", "-i", "testsrc=size=321x241:rate=25:duration=2",
        "-f", "lavfi", "-i", "sine=duration=2", "-i", subtitles, "-c:v", "ffv1", "-c:a", "aac", "-c:s", "srt", "-shortest");
    var h264 = await Make("h264 aac.mp4", "-f", "lavfi", "-i", "testsrc=size=640x360:rate=25:duration=2",
        "-f", "lavfi", "-i", "sine=duration=2", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest");
    var audio = await Make("звук с пробелом.wav", "-f", "lavfi", "-i", "sine=duration=2", "-ac", "2");
    var image = await Make("картинка прозрачная.png", "-f", "lavfi", "-i", "color=c=red@0.0:s=320x240,format=rgba", "-frames:v", "1");
    var gif = await Make("анимация.gif", "-f", "lavfi", "-i", "testsrc=size=100x80:rate=10:duration=1");
    var originals = new[] { video, h264, audio, image, gif }.ToDictionary(p => p, Hash);

    async Task<string?> Convert_(string input, ConversionOptions options, string label)
    {
        try
        {
            var media = await MediaInfo.ProbeAsync(ffmpeg, input);
            var plan = ArgumentBuilder.Build(media, options, ffmpeg);
            var output = OutputPath.Suggest(input, null, null, options.Format, []);
            await Converter.ConvertAsync(ffmpeg, media, plan, output, null, default);
            Check(File.Exists(output) && output.EndsWith("." + options.Format), label);
            return output;
        }
        catch (Exception e)
        {
            Check(false, $"{label}: {e.Message}");
            return null;
        }
    }

    // Каждый формат с настройками по умолчанию и каждый программный кодировщик.
    foreach (var input in new[] { video, h264, audio, image, gif })
    {
        var media = await MediaInfo.ProbeAsync(ffmpeg, input);
        foreach (var format in Presets.FormatsFor(media, ffmpeg))
            await Convert_(input, new ConversionOptions(format.Id), $"{Path.GetFileName(input)} -> {format.Id}");
    }
    foreach (var format in Presets.Formats.Where(f => Presets.IsAvailable(f, ffmpeg)))
    {
        var source = format.Kind switch { MediaKind.Video => video, MediaKind.Audio => audio, _ => image };
        var encoders = (format.Kind == MediaKind.Audio ? format.AudioEncoders : format.VideoEncoders)
            .Where(e => ffmpeg.Encoders.Contains(e) && !e.Contains('_') | e.StartsWith("pcm_"));
        foreach (var encoder in encoders)
        {
            var options = format.Kind == MediaKind.Audio
                ? new ConversionOptions(format.Id) { AudioCodec = encoder }
                : new ConversionOptions(format.Id) { VideoCodec = encoder };
            if (format.Kind != MediaKind.Image) await Convert_(source, options, $"{format.Id}/{encoder}");
        }
    }
    foreach (var quality in Enum.GetValues<Quality>())
    {
        await Convert_(h264, new("mp4") { VideoCodec = "libx264", Quality = quality }, "quality video " + quality);
        await Convert_(audio, new("mp3") { Quality = quality }, "quality audio " + quality);
        await Convert_(image, new("webp") { Quality = quality }, "quality webp " + quality);
    }
    await Convert_(h264, new("mp4") { Height = 240, Fps = 30, Quality = Quality.Custom, VideoBitrateK = 500, AudioBitrateK = 96 }, "resize/fps/bitrate");
    await Convert_(image, new("jpg") { Height = 120 }, "alpha + resize");

    // Все пункты меню.
    foreach (var operation in Presets.Operations)
    {
        var input = operation.Kind switch { MediaKind.Video => h264, MediaKind.Audio => audio, _ => image };
        var media = await MediaInfo.ProbeAsync(ffmpeg, input);
        await Convert_(input, Presets.OptionsFor(operation.Id, media, ffmpeg), "menu " + operation.Id);
    }

    // Содержимое результата.
    var info = await MediaInfo.ProbeAsync(ffmpeg, h264);
    Check(!ArgumentBuilder.Build(info, new("mkv"), ffmpeg).Reencodes, "h264 -> mkv без перекодирования");
    Check(ArgumentBuilder.Build(info, new("webm"), ffmpeg).Reencodes, "h264 -> webm перекодируется");
    var resized = await Convert_(h264, new("mkv") { Height = 180 }, "resize mkv");
    if (resized is not null) Check((await MediaInfo.ProbeAsync(ffmpeg, resized)).Video.First() is { Width: 320, Height: 180 }, "размер 320x180");
    var subbed = await Convert_(video, new("mp4"), "subtitles mp4");
    if (subbed is not null) Check((await MediaInfo.ProbeAsync(ffmpeg, subbed)).Subtitles.Any(), "субтитры сохранены");
    var white = await Convert_(image, new("bmp"), "alpha bmp");
    if (white is not null)
    {
        var bytes = File.ReadAllBytes(white);
        Check(bytes[^10] == 255 && bytes[^11] == 255 && bytes[^12] == 255, "прозрачность стала белой");
    }
    var animated = await Convert_(gif, new("webp"), "gif -> animated webp");
    if (animated is not null) Check(System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(animated)).Contains("ANMF"), "webp анимирован");

    // Имя с «%» не должно читаться как шаблон соседних файлов.
    var neighbour = await Make("n.png", "-f", "lavfi", "-i", "color=c=blue:s=32x32", "-frames:v", "1");
    File.Move(neighbour, Path.Combine(root, "a1.png"));
    var wide = await Make("w.png", "-f", "lavfi", "-i", "color=c=green:s=64x48", "-frames:v", "1");
    var percent = Path.Combine(root, "a%d.png");
    File.Move(wide, percent);
    Check((await MediaInfo.ProbeAsync(ffmpeg, percent)).Video.First().Width == 64, "%: читается выбранный файл");
    foreach (var format in new[] { "jpg", "bmp", "tiff" })
    {
        var result = await Convert_(percent, new(format), "%: " + format);
        if (result is not null) Check((await MediaInfo.ProbeAsync(ffmpeg, result)).Video.First().Width == 64, "%: верный результат " + format);
    }
    var percentVideo = Path.Combine(root, "100% видео %d.mp4");
    File.Copy(h264, percentVideo);
    await Convert_(percentVideo, new("mkv"), "%: видео");

    // Профили совместимости: кодек, рамка, частота кадров, стерео.
    var big = await Make("большое.mkv", "-f", "lavfi", "-i", "testsrc=size=2560x1440:rate=50:duration=1",
        "-f", "lavfi", "-i", "sine=duration=1", "-ac", "6", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", "-shortest");
    var vertical = await Make("вертикальное.mp4", "-f", "lavfi", "-i", "testsrc=size=1440x2560:rate=25:duration=1",
        "-c:v", "libx264", "-preset", "ultrafast");
    var small = h264;
    foreach (var profile in Presets.Profiles)
    {
        Check(Presets.IsAvailable(profile, ffmpeg), "профиль доступен " + profile.Id);
        foreach (var input in new[] { big, vertical, small })
        {
            var result = await Convert_(input, Presets.OptionsFor(profile), $"профиль {profile.Id} / {Path.GetFileName(input)}");
            if (result is null) continue;
            var made = await MediaInfo.ProbeAsync(ffmpeg, result);
            var picture = made.Video.First();
            Check(Math.Max(picture.Width, picture.Height) <= profile.LongSide
                && Math.Min(picture.Width, picture.Height) <= profile.ShortSide
                && picture.Width % 2 == 0 && picture.Height % 2 == 0 && picture.Fps <= profile.MaxFps + 0.01,
                $"рамка {profile.Id}: {picture.Width}x{picture.Height}@{picture.Fps}");
            if (input == small) Check(picture is { Width: 640, Height: 360 }, "профиль не увеличивает " + profile.Id);
            Check(made.Audio.All(a => a.Channels <= 2), "стерео " + profile.Id);
        }
    }
    var bigInfo = await MediaInfo.ProbeAsync(ffmpeg, big);
    Check(ArgumentBuilder.Build(bigInfo, Presets.OptionsFor(Presets.GetProfile("tv1080")), ffmpeg).Warnings.Any(w => w.Contains("стерео")),
        "предупреждение о стерео");
    await Convert_(image, new("webp") { Quality = Quality.Custom, Crf = 95 }, "webp качество 95");

    // Стадии, техническая информация, пути.
    var stages = new List<ConversionStage>();
    var log = new List<string>();
    var h264Info = await MediaInfo.ProbeAsync(ffmpeg, h264);
    var staged = OutputPath.Suggest(h264, null, "стадии", "mkv", []);
    await Converter.ConvertAsync(ffmpeg, h264Info, ArgumentBuilder.Build(h264Info, new("mkv"), ffmpeg), staged, null, default, stages.Add, log.Add);
    Check(stages.SequenceEqual([ConversionStage.Converting, ConversionStage.Verifying, ConversionStage.Saving]), "порядок стадий");
    Check(log.FirstOrDefault()?.StartsWith("ffmpeg ") == true, "команда в технической информации");
    try { OutputPath.Suggest(h264, "Видео", null, "mp4", []); Check(false, "относительная папка"); }
    catch (ConversionException) { Check(true, "относительная папка"); }
    var longStem = Path.GetFileNameWithoutExtension(OutputPath.Suggest(Path.Combine(root, new string('a', 230) + ".mp4"), null, null, "mkv", []));
    Check(longStem.Length == 180, "длинное имя укорочено");

    // Отказы и защита файлов.
    async Task Throws<T>(Func<Task> action, string name) where T : Exception
    {
        try { await action(); Check(false, name + ": нет ошибки"); }
        catch (T) { Check(true, name); }
    }
    var plan = ArgumentBuilder.Build(info, new("mp4"), ffmpeg);
    await Throws<ConversionException>(() => Converter.ConvertAsync(ffmpeg, info, plan, h264, null, default), "выход = исходник");
    await Throws<ConversionException>(() => Converter.ConvertAsync(ffmpeg, info, plan, h264.ToUpperInvariant(), null, default), "выход = исходник (регистр)");
    var existing = Path.Combine(root, "занято.mp4");
    File.WriteAllText(existing, "не трогать");
    await Throws<ConversionException>(() => Converter.ConvertAsync(ffmpeg, info, plan, existing, null, default), "существующий файл");
    Check(File.ReadAllText(existing) == "не трогать", "существующий файл не изменён");
    Check(OutputPath.Suggest(h264, null, "занято", "mp4", []).EndsWith("занято (2).mp4"), "конфликт имени");
    Check(OutputPath.Suggest(h264, null, "новое", "mp4", [Path.Combine(root, "новое.mp4")]).EndsWith("новое (2).mp4"), "конфликт в очереди");
    foreach (var bad in new[] { @"..\x", "a/b", "CON", "x?", "" })
        await Throws<ConversionException>(() => { OutputPath.ValidateName(bad); return Task.CompletedTask; }, $"имя «{bad}»");
    var dashed = await Convert_(h264, new("mkv"), "обычный выход");
    var dashOutput = OutputPath.Suggest(h264, null, "-y -i evil", "mkv", []);
    await Converter.ConvertAsync(ffmpeg, info, ArgumentBuilder.Build(info, new("mkv"), ffmpeg), dashOutput, null, default);
    Check(File.Exists(dashOutput), "имя с дефисом не становится аргументом");

    var broken = Path.Combine(root, "битый.mp4");
    File.WriteAllText(broken, "это не видео");
    await Throws<ConversionException>(() => MediaInfo.ProbeAsync(ffmpeg, broken), "повреждённый файл");
    await Throws<ConversionException>(async () => ArgumentBuilder.Build(await MediaInfo.ProbeAsync(ffmpeg, audio), new("mp4"), ffmpeg), "аудио -> видео");
    await Throws<ConversionException>(async () => Presets.OptionsFor("extract", await MediaInfo.ProbeAsync(ffmpeg, image), ffmpeg), "извлечь аудио из фото");

    // Отмена во время работы.
    var longVideo = await Make("долгое.mp4", "-f", "lavfi", "-i", "testsrc=size=1280x720:rate=30:duration=60", "-c:v", "libx264", "-preset", "ultrafast");
    var longInfo = await MediaInfo.ProbeAsync(ffmpeg, longVideo);
    var cancelled = Path.Combine(root, "отменён.mkv");
    using (var source = new CancellationTokenSource())
    {
        var reports = 0;
        var progress = new SyncProgress(p => { if (p.Fraction > 0) { reports++; source.Cancel(); } });
        var slow = ArgumentBuilder.Build(longInfo, new("mkv") { VideoCodec = "libx265" }, ffmpeg);
        await Throws<OperationCanceledException>(() => Converter.ConvertAsync(ffmpeg, longInfo, slow, cancelled, progress, source.Token), "отмена");
        Check(reports > 0, "прогресс поступает");
    }
    Check(!File.Exists(cancelled), "после отмены нет результата");
    Check(!Directory.GetFiles(root, "*.partial*").Any(), "нет временных файлов");

    // ---------- GIF из видео ----------
    var clip = await Make("ролик.mp4", "-f", "lavfi", "-i", "testsrc=size=640x360:rate=25:duration=6",
        "-f", "lavfi", "-i", "sine=duration=6", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-shortest");
    var clipHash = Hash(clip);
    var clipInfo = await MediaInfo.ProbeAsync(ffmpeg, clip);
    Check(Presets.FormatsFor(clipInfo, ffmpeg).Any(f => f.Id == "gif"), "GIF доступен для видео");
    var part = new ConversionOptions("gif") { Start = 1, End = 3, Fps = 10, Width = 320 };
    var gifFile = await Convert_(clip, part, "gif из фрагмента");
    if (gifFile is not null)
    {
        var details = await MediaInfo.ProbeAsync(ffmpeg, gifFile);
        Check(details.Video.First() is { Width: 320, Height: 180 }, "ширина GIF");
        Check(Math.Abs(details.Duration - 2) < 0.25, "длина фрагмента GIF: " + details.Duration);
        Check(details.Video.First().Frames is >= 18 and <= 22, "число кадров GIF: " + details.Video.First().Frames);
    }
    var narrow = await Convert_(clip, new("gif") { Width = 1080 }, "gif без увеличения");
    if (narrow is not null) Check((await MediaInfo.ProbeAsync(ffmpeg, narrow)).Video.First().Width == 640, "GIF не увеличивает");
    foreach (var quality in new[] { Quality.Maximum, Quality.Balanced, Quality.Small })
        await Convert_(clip, part with { Quality = quality }, "gif " + quality);
    Check(Gif.Plan(clipInfo, part, ffmpeg).Warnings.Count == 0, "короткий GIF без предупреждений");
    var longClip = clipInfo with { Duration = 600 };
    Check(Gif.Plan(longClip, new("gif") { Width = 800 }, ffmpeg).Warnings.Count == 2, "предупреждения о длине и размере");
    Check(Gif.Plan(longClip, part, ffmpeg).Warnings.Count == 0, "обрезка убирает предупреждения");
    Check(Gif.EstimateBytes(clipInfo, part) < Gif.EstimateBytes(clipInfo, part with { End = 6 }), "оценка растёт с длиной");
    Check(Converter.EstimateSize(clipInfo, part) == Gif.EstimateBytes(clipInfo, part), "оценка для проверки места");
    foreach (var bad in new[] { part with { Start = 3, End = 2 }, part with { Start = -1 }, part with { Start = 7 },
        part with { End = -1 }, part with { Fps = 60 }, part with { Width = -1 } })
        Refused(() => ArgumentBuilder.Build(clipInfo, bad, ffmpeg), $"неверный фрагмент {bad.Start}-{bad.End} {bad.Fps} {bad.Width}");
    string[] TempFolders() => Directory.GetDirectories(Path.GetTempPath(), "ffc-gif-*");
    var before = TempFolders().Length;
    var measured = await Gif.MeasureAsync(ffmpeg, clipInfo, part, default);
    Check(gifFile is not null && measured > new FileInfo(gifFile).Length / 3 && measured < new FileInfo(gifFile).Length * 3, "пробная оценка: " + measured);
    var preview = await Gif.PreviewAsync(ffmpeg, clipInfo, part, default);
    Check(preview.Count is >= 18 and <= 22 && preview.All(f => f.Length > 100 && f[1] == 'P' && f[2] == 'N'), "кадры предпросмотра: " + preview.Count);
    Check(TempFolders().Length == before, "временные папки GIF удалены");
    // Отмена на этапе палитры не оставляет ни палитры, ни результата.
    var stopped = Path.Combine(root, "отмена.gif");
    using (var source = new CancellationTokenSource())
    {
        await Throws<OperationCanceledException>(() => Converter.ConvertAsync(ffmpeg, clipInfo,
            ArgumentBuilder.Build(clipInfo, part, ffmpeg), stopped, null, source.Token,
            stage => { if (stage == ConversionStage.Palette) source.Cancel(); }), "отмена GIF");
    }
    Check(!File.Exists(stopped) && !Directory.GetFiles(root, "*.partial*").Any(), "после отмены GIF чисто");
    Check(Hash(clip) == clipHash, "исходник GIF не изменён");

    // ---------- Меню ----------
    Check(Presets.Operations.Select(o => o.Id).Distinct().Count() == Presets.Operations.Length, "идентификаторы меню уникальны");
    Check(Presets.Operations.GroupBy(o => o.Kind).All(g => g.Count() <= 16), "Windows показывает не больше 16 пунктов");
    foreach (var (id, input) in new[] { ("gif", clip), ("gifsettings", clip), ("mov", clip), ("to-ogg", audio), ("togif", image) })
    {
        var details = await MediaInfo.ProbeAsync(ffmpeg, input);
        await Convert_(input, Presets.OptionsFor(id, details, ffmpeg), "пункт меню " + id);
    }

    // ---------- SVG и неподдерживаемые файлы ----------
    var svg = Path.Combine(root, "значок.svg");
    File.WriteAllText(svg, "<svg xmlns='http://www.w3.org/2000/svg' width='40' height='20'><rect width='20' height='20' fill='red'/></svg>");
    if (ffmpeg.Decoders.Contains("librsvg"))
    {
        var details = await MediaInfo.ProbeAsync(ffmpeg, svg);
        Check(details.Kind == MediaKind.Image && Presets.FormatsFor(details, ffmpeg).Select(f => f.Id).SequenceEqual(["png"]), "SVG только в PNG");
        Check(Presets.OptionsFor(null, details, ffmpeg).Format == "png", "PNG по умолчанию для SVG");
        var png = await Convert_(svg, new("png"), "svg в png");
        if (png is not null) Check((await MediaInfo.ProbeAsync(ffmpeg, png)).Video.First() is { Width: 40, Height: 20 }, "размер SVG");
        var large = await Convert_(svg, new("png") { Height = 200 }, "svg крупнее");
        if (large is not null) Check((await MediaInfo.ProbeAsync(ffmpeg, large)).Video.First() is { Width: 400, Height: 200 }, "растеризация в нужном размере");
    }
    else Console.WriteLine("SKIP SVG: в сборке нет librsvg");
    Check((FileHandlers.SvgUnavailable(ffmpeg, null) is null) == ffmpeg.Decoders.Contains("librsvg"), "SVG без Inkscape зависит от FFmpeg");
    Check(FileHandlers.SvgUnavailable(null, new ToolStatus(ToolId.Inkscape, "x", new Version(1, 4), "")) is null, "SVG через Inkscape");

    // ---------- Время и темы ----------
    foreach (var (text, value) in new (string, double?)[] { ("", null), ("90", 90), ("1:30", 90), ("0:01:30.5", 90.5), ("2,5", 2.5) })
        Check(Timecode.TryParse(text, out var seconds) && seconds == value, "время " + text);
    foreach (var text in new[] { "a", "-5", "1:99", "1:2:3:4", "1e9", "NaN" })
        Check(!Timecode.TryParse(text, out _), "неверное время " + text);
    Check(Timecode.TryParse(Timecode.Format(3725.5), out var again) && again == 3725.5, "время туда и обратно");
    foreach (var (seconds, shown) in new (double, string)[] { (135, "00:02:15"), (8100, "02:15:00"), (5400, "01:30:00"), (90.5, "00:01:30.5") })
        Check(Timecode.Format(seconds) == shown, "формат " + shown);
    foreach (var theme in ThemePreset.BuiltIn)
        Check(theme.IsValid() && ThemePreset.Parse(theme.ToJson()) == theme, "пресет " + theme.Name);
    foreach (var json in new[] { "{}", "не json", "null", """{"Name":"x","Base":"neon"}""",
        """{"Name":"x","Base":"dark","Background":"#FFFFFF"}""", """{"Name":"x","Base":"dark","Accent":"red"}""",
        "{\"Name\":\"" + new string('a', 5000) + "\",\"Base\":\"dark\"}" })
        Refused(() => ThemePreset.Parse(json), "пресет отклонён: " + json[..Math.Min(30, json.Length)]);

    // ---------- Переводы ----------
    var repository = new DirectoryInfo(AppContext.BaseDirectory);
    while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "FFmpegConverter.slnx"))) repository = repository.Parent;
    Check(repository is not null, "найдены исходники");

    // Ни один исходный файл не должен быть скрыт .gitignore: иначе он есть у автора, но не в CI.
    if (repository is not null && Directory.Exists(Path.Combine(repository.FullName, ".git")))
    {
        var git = new System.Diagnostics.ProcessStartInfo("git") { RedirectStandardOutput = true, UseShellExecute = false };
        // ignorecase=true — как в Windows, чтобы ошибка ловилась на любой системе
        foreach (var argument in new[] { "-C", repository.FullName, "-c", "core.ignorecase=true", "-c", "core.quotepath=false",
                     "ls-files", "--others", "--ignored", "--exclude-standard", "--", "src", "tests", "tools" })
            git.ArgumentList.Add(argument);
        try
        {
            using var process = System.Diagnostics.Process.Start(git)!;
            var hidden = process.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(f => !f.Split('/').Any(part => part is "bin" or "obj")).ToList();
            process.WaitForExit();
            Check(process.ExitCode == 0 && hidden.Count == 0, "исходники скрыты .gitignore: " + string.Join(", ", hidden));
        }
        catch (System.ComponentModel.Win32Exception) { Console.WriteLine("SKIP .gitignore: git не найден"); }
    }
    if (repository is not null)
    {
        var russian = new System.Text.RegularExpressions.Regex("[а-яА-ЯёЁ]");
        var used = new HashSet<string>();
        var sources = Directory.GetFiles(Path.Combine(repository.FullName, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
        foreach (var file in sources)
        {
            var text = File.ReadAllText(file);
            if (file.EndsWith(".cs"))
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"Loc\.T\(\s*""((?:[^""\\]|\\.)*)"""))
                    used.Add(System.Text.RegularExpressions.Regex.Unescape(m.Groups[1].Value));
            if (file.EndsWith(".xaml"))
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"\{l:T '([^']*)'\}"))
                    used.Add(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value));
            if (file.EndsWith(".xaml"))
                Check(!System.Text.RegularExpressions.Regex.IsMatch(text, "(Content|Text|Header|ToolTip|Title)=\"[^\"{]*[а-яА-Я]"), "непереведённый текст в " + Path.GetFileName(file));
        }
        used.UnionWith(Presets.Profiles.SelectMany(p => new[] { p.Title, p.Description }));
        used.UnionWith(Presets.Operations.Select(o => o.Title));
        used.UnionWith(Presets.Formats.Select(f => f.Title));
        used.UnionWith(ThemePreset.BuiltIn.Select(p => p.Name));
        used.RemoveWhere(k => !russian.IsMatch(k));
        used.UnionWith(FileHandlers.Operations.Select(o => o.Title).Append(FileHandlers.Info.Title));
        Check(used.Count > 340, "найдено строк: " + used.Count);
        var keys = Loc.Load("ru").Keys.Order(StringComparer.Ordinal).ToList();
        foreach (var code in new[] { "en", "pl" })
            Check(Loc.Load(code).Keys.Order(StringComparer.Ordinal).SequenceEqual(keys), "одинаковый набор ключей ru/" + code);
        foreach (var (code, _) in Loc.Languages)
        {
            var words = Loc.Load(code);
            foreach (var key in used)
            {
                var found = words.TryGetValue(key, out var translation);
                Check(found, $"{code}: нет перевода «{key}»");
                if (found) Check(Holes(key) == Holes(translation!), $"{code}: подстановки «{key}»");
            }
        }
        string Holes(string text) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(text, @"\{\d[^}]*\}").Select(m => m.Value).Order());
    }
    Check(Loc.Languages.Select(l => l.Code).Order().SequenceEqual(["en", "pl", "ru"]), "три языка");
    Loc.SetLanguage("en");
    Check(Loc.T("Отмена") == "Cancel" && Loc.T("Готово: {0} из {1}", 1, 2) == "Done: 1 of 2", "английский");
    Loc.SetLanguage("auto", "pl");
    Check(Loc.T("Отмена") == "Anuluj", "язык системы");
    Loc.SetLanguage("auto", "de");
    Check(Loc.Current == "en", "неизвестный язык системы — английский");
    Loc.SetLanguage("ru");
    Check(Loc.T("Отмена") == "Отмена", "русский из Lang/ru.json");
    Check(Loc.T("строки нет в словарях") == "строки нет в словарях", "неизвестная строка остаётся как есть");

    foreach (var (path, hash) in originals) Check(Hash(path) == hash, "исходник не изменён: " + Path.GetFileName(path));

    await ToolChecks();

    var saved = Environment.GetEnvironmentVariable("PATH");
    Environment.SetEnvironmentVariable("PATH", root);
    Check(await FFmpeg.LocateAsync(Path.Combine(root, "нет такой")) is null, "отсутствие FFmpeg");
    Environment.SetEnvironmentVariable("PATH", saved);

    async Task ToolChecks()
    {
        var work = Directory.CreateDirectory(Path.Combine(root, "инструменты")).FullName;
        string New(string name) => Directory.CreateDirectory(Path.Combine(work, name)).FullName;

        // ---------- Выбор обработчика ----------
        foreach (var (name, category) in new[] { ("a.DOCX", FileCategory.Document), ("a.pdf", FileCategory.Document),
                     ("a.7z", FileCategory.Archive), ("a.rar", FileCategory.Archive), ("a.iso", FileCategory.Archive), ("a.svg", FileCategory.Svg) })
            Check(FileHandlers.Find(name)?.Category == category, "обработчик " + name);
        Check(FileHandlers.Find("a.mp4") is null, "видео обрабатывает FFmpeg");
        var office = FileHandlers.Find("a.docx")!;
        Check(office.OperationsFor("a.pdf").Select(o => o.Id).SequenceEqual(["pdf-docx", "pdf-txt", "pdf-md"]), "PDF → DOCX, TXT и Markdown");
        Check(office.OperationsFor("a.txt").Select(o => o.Id).SequenceEqual(["doc-pdf", "doc-docx", "doc-odt", "doc-rtf", "txt-md", "txt-html"]), "TXT → PDF, DOCX и Markdown");
        Check(office.OperationsFor("a.docx").All(o => o.Id != "doc-docx"), "нет преобразования в тот же формат");
        Check(office.OperationsFor("a.doc").Any(o => o.Id == "doc-docx") && office.OperationsFor("a.xlsx").Any(o => o.Id == "calc-ods"), "приоритетные операции");
        Check(!ArchiveHandler.RepackOperations.Any(o => o.Id.Contains("rar")), "RAR не создаётся");
        Check(new ArchiveHandler().OperationsFor("a.zip").Select(o => o.Id).SequenceEqual(["repack-7z", "repack-tar", "repack-targz", "repack-wim"]), "нет перепаковки в тот же формат");
        Check(new ArchiveHandler().OperationsFor("a.tar").Select(o => o.Id).SequenceEqual(["repack-7z", "repack-zip", "repack-targz", "repack-wim"]), "действия для TAR");
        Check(new ArchiveHandler().OperationsFor("a.tar.gz").Select(o => o.Id).SequenceEqual(["repack-7z", "repack-zip", "repack-tar", "repack-wim"]), "действия для TAR.GZ");
        Check(new ArchiveHandler().OperationsFor("a.wim").All(o => o.Id != "repack-wim"), "WIM не перепаковывается в WIM");
        Refused(() => ArchiveHandler.CreateArguments("wim", 5, "секрет", "a.wim"), "WIM без пароля");
        Check(FileHandlers.Operations.All(o => o.Id != "unpack" && !o.Id.StartsWith("pack-")), "распаковки и упаковки нет");
        Check(FileHandlers.Operations.Select(o => o.Id).Concat(Presets.Operations.Select(o => o.Id)).GroupBy(i => i).All(g => g.Count() == 1), "идентификаторы действий уникальны");

        // ---------- Обнаружение ----------
        var nothing = await ExternalTools.LocateAsync(ToolId.SevenZip, Path.Combine(work, "нет"), default, "relative");
        Check(!nothing.Found || Path.IsPathFullyQualified(nothing.Path!), "относительный PATH не используется");
        var wrong = Path.Combine(work, "evil.exe");
        File.WriteAllText(wrong, "x");
        Check(!ExternalTools.Candidates(ExternalTools.Info(ToolId.SevenZip), wrong, "").Contains(wrong), "чужое имя программы не принимается");
        foreach (var id in Enum.GetValues<ToolId>())
            Check(ExternalTools.Info(id).DownloadPage.StartsWith("https://"), "официальная страница " + id);

        // ---------- Аргументы ----------
        var arguments = ArchiveHandler.CreateArguments("7z", 9, "p w", "out.7z");
        Check(arguments.Contains("-pp w") && arguments.Contains("-mhe=on") && arguments.Contains("-mx=9"), "аргументы 7z");
        Check(arguments.SequenceEqual(arguments.Take(arguments.IndexOf("--")).Concat(["--", "out.7z", "*"])), "имена идут после --");
        Check(ArchiveHandler.CreateArguments("zip", 5, "p", "out.zip").Contains("-mem=AES256"), "ZIP шифруется AES-256");
        Refused(() => ArchiveHandler.CreateArguments("zip", 5, "пароль", "o"), "не-латинский пароль ZIP отклонён с объяснением");
        Refused(() => ArchiveHandler.CreateArguments("tar", 5, "x", "o"), "TAR без пароля");
        Refused(() => ArchiveHandler.CreateArguments("7z", 10, null, "o"), "неверный уровень сжатия");
        Check(!Log.Command("7z.exe", ["a", "-pсекрет", "x"]).Contains("секрет"), "пароль не попадает в журнал");

        // ---------- TXT в любой кодировке ----------
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        const string Russian = "Привет, мир! Это обычный текст.", Polish = "Zażółć gęślą jaźń — zwykły tekst.";
        Check(LibreOfficeHandler.DecodeText(System.Text.Encoding.GetEncoding(1251).GetBytes(Russian), 1250) == Russian, "кириллица 1251 на польской Windows");
        Check(LibreOfficeHandler.DecodeText(System.Text.Encoding.GetEncoding(1250).GetBytes(Polish.Replace('—', '-')), 1250) == Polish.Replace('—', '-'), "польский 1250");
        Check(LibreOfficeHandler.DecodeText(System.Text.Encoding.UTF8.GetBytes(Polish), 1251) == Polish, "UTF-8 без BOM");
        Check(LibreOfficeHandler.DecodeText([.. System.Text.Encoding.Unicode.Preamble, .. System.Text.Encoding.Unicode.GetBytes(Russian)], 1250) == Russian, "UTF-16");

        // ---------- Трассировка: аргументы и очистка результата ----------
        var trace = InkscapeHandler.TraceArguments(new("img-svg", ["a.png"]) { Colors = 16, RemoveBackground = true }, "output.svg", "input.png");
        Check(trace[0] == "--actions=select-all;object-trace:16,true,true,true,2,1.0,0.2;export-filename:output.svg;export-plain-svg;export-do" && trace[1] == "input.png", "аргументы трассировки");
        var traced = Path.Combine(work, "traced.svg");
        File.WriteAllText(traced, "<svg xmlns='http://www.w3.org/2000/svg'><image href='input.png'/><path d='M0 0h1v1z'/></svg>");
        InkscapeHandler.KeepOnlyVectors(traced);
        Check(!File.ReadAllText(traced).Contains("<image") && File.ReadAllText(traced).Contains("<path"), "картинка убрана, контуры остались");
        File.WriteAllText(traced, "<svg xmlns='http://www.w3.org/2000/svg'><image href='input.png'/></svg>");
        Refused(() => InkscapeHandler.KeepOnlyVectors(traced), "нет контуров — ошибка");
        Check(!InkscapeHandler.CanTrace(new(ToolId.Inkscape, "x", new Version(1, 3, 2), "")) && InkscapeHandler.CanTrace(new(ToolId.Inkscape, "x", new Version(1, 4), "")), "трассировка только с 1.4");

        // ---------- Сведения о файле ----------
        var report = new System.Text.StringBuilder();
        FileReport.Append(report, """{"format":{"format_name":"mov,mp4","duration":"135.5","bit_rate":"1500000"},"streams":[{"index":0,"codec_type":"video","codec_name":"hevc","width":1920,"height":1080,"avg_frame_rate":"30000/1001","color_transfer":"smpte2084"},{"index":1,"codec_type":"audio","codec_name":"aac","channels":2,"tags":{"language":"pol","title":"a\nb"}}]}""");
        var described = report.ToString();
        Check(described.Contains("H.265 (HEVC)") && described.Contains("AAC") && described.Contains("1920×1080") && described.Contains("00:02:15.5")
            && described.Contains("HDR: ") && described.Contains("pol") && described.Contains("a b"), "отчёт о дорожках: " + described);
        if (ffmpeg is not null)
        {
            var real = await FileReport.BuildAsync(clip, ffmpeg);
            Check(real.Contains("H.264 (AVC)") || real.Contains("MPEG-4 Part 2"), "кодек настоящего видео: " + real);
            Check(real.StartsWith(FileReport.Basic(clip)), "сначала общие свойства, затем технические");
        }
        var note = Path.Combine(work, "note.txt");
        File.WriteAllText(note, "не видео");
        Check(!(await FileReport.BuildAsync(note, ffmpeg)).Contains(Loc.T("Кодек")), "для текста ffprobe не запускается");
        var basic = FileReport.Basic(note);
        Check(basic.Contains("note.txt") && basic.Contains(work + Path.DirectorySeparatorChar) && basic.Contains("TXT")
            && basic.Split('\n').Length == 5 && !FileReport.HasTechnical(note), "общие свойства: " + basic);
        Check(FileReport.CodecName("h264") == "H.264 (AVC)" && FileReport.CodecName("pcm_s16le") == "PCM (s16le)" && FileReport.CodecName("xyz") == "XYZ", "названия кодеков");

        Check(Markdown.ToHtml("[`код`](http://a) и [**b**](http://c)").Contains("<a href=\"http://a\"><code>код</code></a>"), "код внутри ссылки не теряется");
        using (var stopped = new CancellationTokenSource())
        {
            stopped.Cancel();
            try { Markdown.ToHtml("# a", token: stopped.Token); Check(false, "разбор отменяется"); }
            catch (OperationCanceledException) { Check(true, "разбор отменяется"); }
        }
        if (!OperatingSystem.IsWindows())
        {
            // Инструмент завершился, но его дочерний процесс держит канал вывода открытым.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var held = await SafeFiles.RunAsync("/bin/sh", ["-c", "echo готово; sleep 40 &"], default);
            Check(held.ExitCode == 0 && held.Output.Contains("готово") && clock.Elapsed.TotalSeconds < 25, "открытый канал не подвешивает программу");
            clock.Restart();
            try { await SafeFiles.RunAsync("/bin/sh", ["-c", "sleep 40"], default, TimeSpan.FromSeconds(1)); Check(false, "ограничение времени"); }
            catch (ConversionException) { Check(clock.Elapsed.TotalSeconds < 20, "ограничение времени"); }
        }

        Check(new MarkdownHandler().OperationsFor("a.html").Select(o => o.Id).SequenceEqual(["html-md", "html-txt", "html-pdf", "html-docx", "html-odt"]), "действия для HTML");
        var plainPage = Path.Combine(work, "строки & <знаки>.txt");
        File.WriteAllText(plainPage, "\n  <b>не тег</b>\r\nвторая");
        var asHtml = File.ReadAllText(await new LibreOfficeHandler().RunAsync(new(ToolId.LibreOffice, null, null, ""), new("txt-html", [plainPage]), null, default));
        Check(asHtml.Contains("<pre>\n\n  &lt;b&gt;не тег&lt;/b&gt;\nвторая</pre>") && asHtml.Contains("&lt;знаки&gt;") == OperatingSystem.IsLinux(), "TXT → HTML без LibreOffice: " + asHtml);

        var profile = LibreOfficeHandler.ProfileSettings();
        Check(profile.Contains("DisableMacrosExecution") && profile.Contains("BlockUntrustedRefererLinks"), "профиль запрещает макросы и ссылки");
        System.Xml.Linq.XDocument.Parse(profile);
        var office7 = LibreOfficeHandler.Arguments(Path.Combine(work, "профиль с пробелом"), "doc-pdf", work, Path.Combine(work, "a.docx"));
        Check(office7[0].StartsWith("-env:UserInstallation=file://") && office7.Contains("--headless") && office7.Contains("pdf:writer_pdf_Export"), "аргументы LibreOffice");

        // ---------- Безопасность путей и списка ----------
        foreach (var bad in new[] { "../x", "a/../../x", "/etc/x", @"\\server\x", @"C:\x", "C:x", "a/CON", "nul.txt", "a./b", "a /b", "file:stream", "a//b", "x\u0001", "" })
            Check(ArchiveHandler.UnsafePath(bad) is not null, "опасный путь " + bad);
        foreach (var good in new[] { "a.txt", "./a/b.txt", "папка/файл с пробелом.txt", "dir/", "..hidden", "-x" })
            Check(ArchiveHandler.UnsafePath(good) is null, "обычный путь " + good);
        ArchiveEntry Entry(string path, long size = 1, bool link = false) => new(path, size, false, link, false);
        Refused(() => ArchiveHandler.Validate([Entry("a"), Entry("A")], null), "совпадение имён без учёта регистра");
        Refused(() => ArchiveHandler.Validate([Entry("a", 1, link: true)], null), "ссылка в архиве");
        Refused(() => ArchiveHandler.Validate([Entry("a", long.MaxValue), Entry("b", long.MaxValue)], 1L << 40), "архивная бомба");
        Refused(() => ArchiveHandler.ParseListing("----------\nPath = a\nPath = b\n", "x"), "подделанный список");

        // ---------- 7-Zip: перепаковка ----------
        var sevenZip = await ExternalTools.LocateAsync(ToolId.SevenZip, null);
        var archive = new ArchiveHandler();
        if (!sevenZip.Found) Console.WriteLine("SKIP 7-Zip не установлен");
        else if (sevenZip.Version < ExternalTools.SafeSevenZip)
        {
            Console.WriteLine("SKIP перепаковка: 7-Zip " + sevenZip.Version);
            var old = Path.Combine(New("старый"), "a.zip");
            ZipFile.CreateFromDirectory(New("пусто-для-zip"), old);
            await Throws<ConversionException>(() => archive.RunAsync(sevenZip, new("repack-7z", [old]), null, default), "старый 7-Zip отклонён");
        }
        else
        {
            var temporary = New("temp");
            Workspace.Root = temporary;
            var source = New("источник");
            File.WriteAllText(Path.Combine(source, "привет мир.txt"), "один");
            File.WriteAllText(Path.Combine(source, ".скрытый"), "три");
            File.WriteAllText(Path.Combine(source, "-x @ключ.txt"), "четыре");
            Directory.CreateDirectory(Path.Combine(source, "папка"));
            Directory.CreateDirectory(Path.Combine(source, "пустая"));
            File.WriteAllText(Path.Combine(source, "папка", "два.txt"), "два");
            var out1 = New("архивы");
            var zipPath = Path.Combine(out1, "набор.zip");
            ZipFile.CreateFromDirectory(source, zipPath);
            var zipHash = Hash(zipPath);

            async Task<string> Contents(string path, string? password = null)
            {
                var target = New("проверка-" + Guid.NewGuid().ToString("N")[..6]);
                var run = await SafeFiles.RunAsync(sevenZip.Path!, ["x", "-y", "-o" + target, "-p" + (password ?? ""), "--", path], default);
                if (run.ExitCode != 0) return "ошибка " + run.Error;
                if (Directory.GetFiles(target) is [var one] && one.EndsWith(".tar")) return "tar";
                return string.Join(';', Directory.EnumerateFileSystemEntries(target, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
                    .Select(e => Path.GetRelativePath(target, e).Replace('\\', '/') + (File.Exists(e) ? "=" + File.ReadAllText(e) : "/")).Order(StringComparer.Ordinal));
            }
            var expected = await Contents(zipPath);

            var sevenZ = await archive.RunAsync(sevenZip, new("repack-7z", [zipPath]), null, default);
            Check(sevenZ.EndsWith("набор.7z") && await Contents(sevenZ) == expected, "ZIP → 7Z: всё содержимое, включая скрытое и пустые папки");
            var back = await archive.RunAsync(sevenZip, new("repack-zip", [sevenZ]), null, default);
            Check(back.EndsWith("набор (2).zip") && await Contents(back) == expected, "7Z → ZIP без перезаписи");
            var tar = await archive.RunAsync(sevenZip, new("repack-tar", [zipPath]), null, default);
            Check(await Contents(tar) == expected, "ZIP → TAR");

            // ---------- TAR и TAR.GZ ----------
            var tarHash = Hash(tar);
            var gzFromTar = await archive.RunAsync(sevenZip, new("repack-targz", [tar]), null, default);
            Check(gzFromTar.EndsWith("набор.tar.gz") && File.ReadAllBytes(gzFromTar) is [0x1F, 0x8B, ..], "TAR → TAR.GZ");
            var tarFromGz = await archive.RunAsync(sevenZip, new("repack-tar", [gzFromTar]), null, default);
            Check(await Contents(tarFromGz) == expected, "TAR.GZ → TAR");
            Check(Hash(tar) == tarHash, "исходный TAR не изменён");

            // ---------- WIM из всех остальных форматов и обратно ----------
            foreach (var input in new[] { zipPath, sevenZ, tar, gzFromTar })
            {
                var before = Hash(input);
                var wim = await archive.RunAsync(sevenZip, new("repack-wim", [input]) { Folder = New("wim-" + Guid.NewGuid().ToString("N")[..4]) }, null, default);
                Check(wim.EndsWith(".wim") && File.ReadAllBytes(wim) is [(byte)'M', (byte)'S', (byte)'W', (byte)'I', (byte)'M', ..]
                    && await Contents(wim) == expected && Hash(input) == before, "в WIM: " + Path.GetFileName(input));
                Check(await Contents(await archive.RunAsync(sevenZip, new("repack-zip", [wim]), null, default)) == expected, "из WIM: " + Path.GetFileName(input));
            }
            Check(Hash(zipPath) == zipHash, "исходный архив не изменён");
            Check(!Directory.EnumerateFileSystemEntries(temporary).Any(), "временная папка очищена");

            var tarGz = Path.Combine(out1, "сжатый.tar.gz");
            using (var stream = File.Create(tarGz))
            using (var gzip = new GZipStream(stream, CompressionLevel.Fastest))
                TarFile.CreateFromDirectory(source, gzip, includeBaseDirectory: false);
            var fromTar = await archive.RunAsync(sevenZip, new("repack-zip", [tarGz]), null, default);
            Check(fromTar.EndsWith("сжатый.zip") && (await Contents(fromTar)).Contains("папка/два.txt=два"), "tar.gz → ZIP без вложенного tar");

            foreach (var (format, secret) in new[] { ("zip", "secret 1"), ("7z", "пароль 1") })
            {
                var locked = Path.Combine(out1, "закрытый-" + format + "." + format);
                await SafeFiles.RunAsync(sevenZip.Path!, ["a", "-p" + secret, "--", locked, Path.Combine(source, "привет мир.txt")], default);
                var operation = format == "zip" ? "repack-7z" : "repack-zip";
                await Throws<PasswordRequiredException>(() => archive.RunAsync(sevenZip, new(operation, [locked]), null, default), "нужен пароль " + format);
                await Throws<PasswordRequiredException>(() => archive.RunAsync(sevenZip, new(operation, [locked]) { Password = "не тот" }, null, default), "неверный пароль " + format);
                if (format == "zip")
                {
                    var still = await archive.RunAsync(sevenZip, new(operation, [locked]) { Password = secret }, null, default);
                    await Throws<PasswordRequiredException>(() => archive.RunAsync(sevenZip, new("repack-zip", [still]), null, default), "пароль сохранён в новом архиве");
                }
                else await Throws<ConversionException>(() => archive.RunAsync(sevenZip, new(operation, [locked]) { Password = secret }, null, default), "не-латинский пароль не переносится в ZIP молча");
            }

            foreach (var name in new[] { "../побег.txt", "a/../../побег.txt", "/abs-побег.txt", "C:/побег.txt" })
            {
                var box = New("zipslip-" + Guid.NewGuid().ToString("N")[..6]);
                var hostile = Path.Combine(box, "hostile.zip");
                using (var zip = ZipFile.Open(hostile, ZipArchiveMode.Create))
                    using (var writer = new StreamWriter(zip.CreateEntry(name).Open())) writer.Write("зло");
                try { await archive.RunAsync(sevenZip, new("repack-7z", [hostile]), null, default); }
                catch (ConversionException) { }
                Check(!Directory.EnumerateFiles(root, "*побег*", SearchOption.AllDirectories).Any() && !File.Exists("/abs-побег.txt"), "Zip Slip " + name);
            }
            var linkTar = Path.Combine(out1, "ссылка.tar");
            using (var stream = File.Create(linkTar))
            using (var writer = new TarWriter(stream, TarEntryFormat.Pax))
                writer.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "link") { LinkName = work });
            await Throws<ConversionException>(() => archive.RunAsync(sevenZip, new("repack-7z", [linkTar]), null, default), "символическая ссылка отклонена");

            var damaged = Path.Combine(out1, "битый.7z");
            File.WriteAllText(damaged, "не архив");
            await Throws<ConversionException>(() => archive.RunAsync(sevenZip, new("repack-zip", [damaged]), null, default), "повреждённый архив");
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            await Throws<OperationCanceledException>(() => archive.RunAsync(sevenZip, new("repack-7z", [zipPath]), null, cancel.Token), "отмена перепаковки");
            Check(!Directory.GetFileSystemEntries(out1, "*.partial*").Any() && !Directory.EnumerateFileSystemEntries(temporary).Any(), "после ошибок чисто");
            Workspace.Root = Path.Combine(work, "нет такой");
            await Throws<ConversionException>(() => archive.RunAsync(sevenZip, new("repack-7z", [zipPath]), null, default), "несуществующая временная папка");
            Workspace.Root = null;
        }

        // ---------- LibreOffice ----------
        var libre = await ExternalTools.LocateAsync(ToolId.LibreOffice, null);
        if (!libre.Found) Console.WriteLine("SKIP LibreOffice не установлен");
        else
        {
            Console.WriteLine(libre.VersionText);
            var documents = New("документы");
            var text = Path.Combine(documents, "отчёт 100%.txt");
            File.WriteAllText(text, "Привет, мир! Zażółć gęślą jaźń.");
            var csv = Path.Combine(documents, "table.fods");
            File.WriteAllText(csv, Flat("spreadsheet", "<office:spreadsheet><table:table table:name=\"A\"><table:table-row><table:table-cell office:value-type=\"string\"><text:p>ячейка</text:p></table:table-cell></table:table-row></table:table></office:spreadsheet>"));
            var slides = Path.Combine(documents, "slides.fodp");
            File.WriteAllText(slides, Flat("presentation", "<office:presentation><draw:page draw:name=\"p1\"/></office:presentation>"));
            // Исходники каждого входного формата делает сам LibreOffice.
            async Task<string> Seed(string input, string filter, string extension)
            {
                var folder = New("seed-" + extension);
                await SafeFiles.RunAsync(libre.Path!, ["-env:UserInstallation=" + new Uri(New("seed-profile")).AbsoluteUri,
                    .. input.EndsWith(".txt") ? new[] { "--infilter=Text (encoded):UTF8" } : [],
                    "--headless", "--convert-to", filter, "--outdir", folder, input], default, TimeSpan.FromMinutes(3));
                return Directory.GetFiles(folder).Single();
            }
            // Для подготовки исходников нужно имя без «%»: LibreOffice читает его как часть адреса.
            var plain = Path.Combine(documents, "seed.txt");
            File.Copy(text, plain);
            var seeds = new List<string> { text };
            foreach (var (filter, extension) in new[] { ("docx:MS Word 2007 XML", "docx"), ("doc:MS Word 97", "doc"), ("odt", "odt"), ("rtf", "rtf") })
                seeds.Add(await Seed(plain, filter, extension));
            foreach (var extension in new[] { "xlsx", "xls", "ods" }) seeds.Add(await Seed(csv, extension, extension));
            foreach (var extension in new[] { "pptx", "ppt", "odp" }) seeds.Add(await Seed(slides, extension, extension));
            var handler = new LibreOfficeHandler();
            var made = New("результаты");
            foreach (var input in seeds)
                foreach (var operation in handler.OperationsFor(input))
                {
                    var label = $"{Path.GetExtension(input)} → {operation.Id}";
                    try
                    {
                        var before = Hash(input);
                        var output = await handler.RunAsync(libre, new(operation.Id, [input]) { Folder = made }, null, default);
                        var head = File.ReadAllBytes(output);
                        var valid = Path.GetExtension(output) switch
                        {
                            ".pdf" => head.AsSpan().StartsWith("%PDF"u8),
                            ".rtf" => head.AsSpan().StartsWith("{\\rtf"u8),
                            ".txt" or ".md" or ".html" => File.ReadAllText(output).Contains("Zażółć"),
                            _ => head.AsSpan().StartsWith("PK"u8),
                        };
                        Check(valid && Hash(input) == before, label);
                    }
                    catch (Exception e) { Check(false, label + ": " + e.Message); }
                }
            var cyrillic = Path.Combine(documents, "cp1251.txt");
            File.WriteAllBytes(cyrillic, System.Text.Encoding.GetEncoding(1251).GetBytes("Привет из старой кодировки\nВторая строка"));
            var fromCp = await handler.RunAsync(libre, new("doc-pdf", [cyrillic]) { Folder = made }, null, default);
            var textBack = await handler.RunAsync(libre, new("pdf-txt", [fromCp]) { Folder = made }, null, default);
            var extracted = File.ReadAllText(textBack);
            Check(extracted.Contains("Привет из старой кодировки") && extracted.Contains("Вторая строка"), "TXT 1251 → PDF → TXT: " + extracted);
            var rebuilt = await handler.RunAsync(libre, new("pdf-docx", [fromCp]) { Folder = made }, null, default);
            using (var zip = ZipFile.OpenRead(rebuilt))
            using (var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open()))
                Check(reader.ReadToEnd().Contains("Вторая строка"), "PDF → DOCX сохраняет текст");
            var broken = Path.Combine(documents, "broken.pdf");
            File.WriteAllText(broken, "не pdf");
            await Throws<ConversionException>(() => handler.RunAsync(libre, new("pdf-txt", [broken]) { Folder = made }, null, default), "повреждённый PDF");
            var first = await handler.RunAsync(libre, new("doc-pdf", [text]), null, default);
            var next = await handler.RunAsync(libre, new("doc-pdf", [text]), null, default);
            Check(first != next && next.EndsWith(" (2).pdf"), "документ не перезаписывается");
            using (var cancel = new CancellationTokenSource(50))
                await Throws<OperationCanceledException>(() => handler.RunAsync(libre, new("doc-pdf", [text]), null, cancel.Token), "отмена документа");

            // Макрос при открытии и внешняя картинка не должны сработать. Это дымовая проверка, а не доказательство:
            // в контрольном прогоне без защиты LibreOffice 24.2 в headless-режиме тоже не обращался по ссылке.
            var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            var marker = Path.Combine(documents, "macro-ran.txt");
            var hostile = Path.Combine(documents, "hostile.fodt");
            File.WriteAllText(hostile, Flat("text", $"<office:text><text:p>x<draw:frame draw:name=\"i\" svg:width=\"2cm\" svg:height=\"2cm\" text:anchor-type=\"as-char\"><draw:image xlink:href=\"http://127.0.0.1:{port}/track.png\"/></draw:frame></text:p></office:text>",
                $"<office:scripts><office:script script:language=\"ooo:Basic\"><ooo:libraries xmlns:ooo=\"http://openoffice.org/2004/office\"><ooo:library-embedded ooo:name=\"Standard\"><ooo:module ooo:name=\"M\"><ooo:source-code>Sub Run\nOpen \"{marker}\" For Output As #1\nPrint #1, 1\nClose #1\nEnd Sub</ooo:source-code></ooo:module></ooo:library-embedded></ooo:libraries></office:script><office:event-listeners><script:event-listener script:language=\"ooo:script\" script:event-name=\"dom:load\" xlink:href=\"vnd.sun.star.script:Standard.M.Run?language=Basic&amp;location=document\"/></office:event-listeners></office:scripts>"));
            // Преобразование идёт через копию с расширением из списка обработчика.
            var hostileOdt = await Seed(hostile, "odt", "hostile-odt");
            while (listener.Pending()) listener.AcceptTcpClient().Dispose();
            File.Delete(marker);
            var hostilePdf = await handler.RunAsync(libre, new("doc-pdf", [hostileOdt]) { Folder = made }, null, default);
            Check(File.Exists(hostilePdf) && !File.Exists(marker), "макрос не выполнен (дымовая проверка)");
            Check(!listener.Pending(), "нет сетевых запросов (дымовая проверка)");
            listener.Stop();
        }

        // ---------- Inkscape ----------
        var inkscape = await ExternalTools.LocateAsync(ToolId.Inkscape, null);
        if (!inkscape.Found) Console.WriteLine("SKIP Inkscape не установлен");
        else
        {
            var drawing = Path.Combine(New("svg"), "значок.svg");
            File.WriteAllText(drawing, "<svg xmlns='http://www.w3.org/2000/svg' width='40' height='20'><rect width='20' height='20' fill='red'/></svg>");
            var png = await new InkscapeHandler().RunAsync(inkscape, new("svg-png", [drawing]), null, default);
            Check((await MediaInfo.ProbeAsync(ffmpeg!, png)).Video.First() is { Width: 40, Height: 20 }, "SVG через Inkscape");
            var svgHandler = new InkscapeHandler();
            var drawingHash = Hash(drawing);
            foreach (var format in new[] { "jpg", "webp", "bmp", "tiff" })
            {
                var made = await svgHandler.RunAsync(inkscape, new("svg-" + format, [drawing]) { Width = 80, FfmpegPath = ffmpeg!.FfmpegPath }, null, default);
                Check((await MediaInfo.ProbeAsync(ffmpeg!, made)).Video.First() is { Width: 80, Height: 40 }, "SVG → " + format);
            }
            var icon = File.ReadAllBytes(await svgHandler.RunAsync(inkscape, new("svg-ico", [drawing]) { FfmpegPath = ffmpeg!.FfmpegPath }, null, default));
            Check(icon is [0, 0, 1, 0, 7, 0, 16, 16, ..], "SVG → ICO с семью размерами");
            var vector = await svgHandler.RunAsync(inkscape, new("svg-pdf", [drawing]), null, default);
            Check(File.ReadAllBytes(vector) is [(byte)'%', (byte)'P', (byte)'D', (byte)'F', ..], "SVG → PDF");
            var eps = await svgHandler.RunAsync(inkscape, new("svg-eps", [drawing]), null, default);
            Check(File.ReadAllText(eps).StartsWith("%!PS"), "SVG → EPS");
            Check(Hash(drawing) == drawingHash, "исходный SVG не изменён");
            if (ffmpeg!.Decoders.Contains("librsvg"))
            {
                var without = await svgHandler.RunAsync(new(ToolId.Inkscape, null, null, ""), new("svg-webp", [drawing]) { Width = 60, FfmpegPath = ffmpeg.FfmpegPath }, null, default);
                Check((await MediaInfo.ProbeAsync(ffmpeg, without)).Video.First() is { Width: 60, Height: 30 }, "SVG → WEBP без Inkscape");
            }
            else Console.WriteLine("SKIP SVG без Inkscape: в FFmpeg нет librsvg");
            var broken = Path.Combine(Path.GetDirectoryName(drawing)!, "битый.svg");
            File.WriteAllText(broken, "<svg");
            await Throws<ConversionException>(() => svgHandler.RunAsync(inkscape, new("svg-png", [broken]), null, default), "повреждённый SVG");
            var odd = Path.Combine(Path.GetDirectoryName(drawing)!, "сложный.svg");
            File.WriteAllText(odd, "<svg xmlns='http://www.w3.org/2000/svg'><script/><image href='other.png'/></svg>");
            Check(InkscapeHandler.Inspect(odd).Count == 2 && svgHandler.WarningsFor(new("svg-jpg", [drawing])).Count == 1, "предупреждения о SVG");
        }

        // ---------- Markdown ----------
        const string Sample = "# Заголовок\n\nАбзац с **жирным**, *курсивом* и [ссылкой](https://example.com/a?b=1&c=2).\n\n- один\n- два\n    1. вложенный\n\n| Имя | Цена |\n| --- | ---: |\n| чай | 5 |\n\n```\n<tag> & **не разметка**\n```\n\n> цитата\n\n- [x] готово\n";
        var html = Markdown.ToHtml(Sample);
        Check(html.Contains("<h1>Заголовок</h1>") && html.Contains("<strong>жирным</strong>") && html.Contains("<em>курсивом</em>")
            && html.Contains("<a href=\"https://example.com/a?b=1&amp;c=2\">ссылкой</a>") && html.Contains("<ol>") && html.Contains("align=\"right\"")
            && html.Contains("&lt;tag&gt; &amp; **не разметка**") && html.Contains("<blockquote>") && html.Contains("☑"), "Markdown → HTML: " + html);
        var returned = Markdown.FromHtml(html);
        Check(returned.Contains("# Заголовок") && returned.Contains("**жирным**") && returned.Contains("*курсивом*")
            && returned.Contains("(https://example.com/a?b=1&c=2)") && returned.Contains("- один") && returned.Contains("\n  1. вложенный")
            && returned.Contains("| чай | 5 |") && returned.Contains("<tag> & **не разметка**") && returned.Contains("> цитата"), "HTML → Markdown: " + returned);
        Check(Markdown.ToHtml(returned).Contains("<table"), "повторный разбор сохраняет таблицу");
        var plainText = Markdown.ToPlainText(Sample);
        Check(plainText.Contains("Заголовок") && plainText.Contains("• один") && plainText.Contains("чай\t5") && !plainText.Contains("](")
            && plainText.Contains("https://example.com"), "Markdown → TXT: " + plainText);
        var fromText = Markdown.FromText("Цена *не* курсив\n# не заголовок\n\n• пункт\n1. первый");
        Check(!Markdown.ToHtml(fromText).Contains("<em>") && !Markdown.ToHtml(fromText).Contains("<h1>")
            && Markdown.ToHtml(fromText).Contains("<li>"), "TXT → Markdown: " + fromText);
        var hostileHtml = Markdown.ToHtml("<script>alert(1)</script> [x](javascript:alert(1)) ![y](file:///etc/passwd)", _ => null);
        Check(!hostileHtml.Contains("<script") && !hostileHtml.Contains("javascript:") && !hostileHtml.Contains("passwd"), "опасная разметка не проходит: " + hostileHtml);
        Check(!Markdown.FromHtml("<style>b{}</style><script>x()</script><a href='javascript:1'>t</a>").Contains("x()"), "скрипты HTML не переносятся");
        var stressClock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var stress in new[] { new string('>', 3000), new string('[', 20000), new string('*', 20000), string.Concat(Enumerable.Repeat("<div>", 5000)), new string('<', 20000) })
            try { Markdown.ToPlainText(stress); Markdown.FromHtml(stress); }
            catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { }
        Check(stressClock.Elapsed < TimeSpan.FromSeconds(60), "странный ввод не подвешивает разбор: " + stressClock.Elapsed);

        var notes = New("markdown");
        var markdownFile = Path.Combine(notes, "заметка.md");
        File.WriteAllText(markdownFile, Sample);
        File.WriteAllText(Path.Combine(notes, "secret.txt"), "x");
        Check(MarkdownHandler.LocalPicture(notes, "../a.png") is null && MarkdownHandler.LocalPicture(notes, "http://x/a.png") is null
            && MarkdownHandler.LocalPicture(notes, "secret.txt") is null, "чужие картинки не берутся");
        var markdownHandler = new MarkdownHandler();
        var markdownHash = Hash(markdownFile);
        var none = new ToolStatus(ToolId.LibreOffice, null, null, "");
        var htmlFile = await markdownHandler.RunAsync(none, new("md-html", [markdownFile]), null, default);
        var txtFile = await markdownHandler.RunAsync(none, new("md-txt", [markdownFile]), null, default);
        Check(File.ReadAllText(htmlFile).Contains("<table") && File.ReadAllText(txtFile).Contains("• два"), "MD → HTML и TXT без инструментов");
        var mdAgain = await markdownHandler.RunAsync(none, new("html-md", [htmlFile]), null, default);
        Check(mdAgain.EndsWith("заметка (2).md") && File.ReadAllText(mdAgain).Contains("# Заголовок") && Hash(markdownFile) == markdownHash, "HTML → MD без перезаписи");
        var office2 = new LibreOfficeHandler();
        var textFile = Path.Combine(notes, "простой.txt");
        File.WriteAllText(textFile, "Первая строка\n- пункт");
        Check(File.ReadAllText(await office2.RunAsync(none, new("txt-md", [textFile]), null, default)).Contains("- пункт"), "TXT → MD без LibreOffice");
        var suite = await ExternalTools.LocateAsync(ToolId.LibreOffice, null);
        if (!suite.Found) Console.WriteLine("SKIP LibreOffice: Markdown → PDF/DOCX");
        else
        {
            var pdf = await markdownHandler.RunAsync(suite, new("md-pdf", [markdownFile]), null, default);
            var docx = await markdownHandler.RunAsync(suite, new("md-docx", [markdownFile]), null, default);
            var odt = await markdownHandler.RunAsync(suite, new("md-odt", [markdownFile]), null, default);
            Check(File.ReadAllBytes(pdf) is [(byte)'%', (byte)'P', (byte)'D', (byte)'F', ..] && File.Exists(odt), "MD → PDF и ODT");
            var pageHash = Hash(htmlFile);
            foreach (var target in new[] { "pdf", "docx", "odt" })
            {
                var made = await markdownHandler.RunAsync(suite, new("html-" + target, [htmlFile]), null, default);
                var start = File.ReadAllBytes(made).AsSpan();
                Check(made.EndsWith("." + target) && (target == "pdf" ? start.StartsWith("%PDF"u8) : start.StartsWith("PK"u8))
                    && Hash(htmlFile) == pageHash, "HTML → " + target);
                if (target != "docx") continue;
                var read = File.ReadAllText(await office2.RunAsync(suite, new("doc-md", [made]), null, default));
                Check(read.Contains("# Заголовок") && read.Contains("чай"), "HTML → DOCX сохраняет содержимое: " + read);
            }
            var fromPdf = File.ReadAllText(await office2.RunAsync(suite, new("pdf-md", [pdf]), null, default));
            Check(fromPdf.Contains("# Заголовок") && fromPdf.Contains("жирным") && fromPdf.Contains("чай"), "PDF → MD: " + fromPdf);
            var fromDocx = File.ReadAllText(await office2.RunAsync(suite, new("doc-md", [docx]), null, default));
            Check(fromDocx.Contains("# Заголовок") && fromDocx.Contains("**жирным**") && fromDocx.Contains("чай") && fromDocx.Contains("| "), "DOCX → MD: " + fromDocx);
        }

        // ---------- Кадр для окна GIF, временная папка с «%» ----------
        var percent = New("темп 100% %d");
        Workspace.Root = percent;
        var frame = await Gif.FrameAsync(ffmpeg!, await MediaInfo.ProbeAsync(ffmpeg!, clip), 0.5, default);
        Check(frame is { Length: > 100 } && frame[1] == 'P' && frame[2] == 'N', "кадр PNG для окна GIF");
        Check(!Directory.EnumerateFileSystemEntries(percent).Any(), "кадр: временная папка очищена");
        Workspace.Root = null;

        // ---------- Меню на выбранном языке ----------
        var tools = new Dictionary<ToolId, ToolStatus>
        {
            [ToolId.LibreOffice] = new(ToolId.LibreOffice, "x", new Version(26, 8), ""),
            [ToolId.SevenZip] = new(ToolId.SevenZip, "x", new Version(26, 2), ""),
            [ToolId.Inkscape] = new(ToolId.Inkscape, "x", new Version(1, 4), ""),
        };
        foreach (var (language, title, repack, information) in new[]
                 {
                     ("ru", "Конвертировать в PDF", "Перепаковать в 7Z", "Информация о файле"),
                     ("en", "Convert to PDF", "Repack as 7Z", "File information"),
                     ("pl", "Konwertuj do PDF", "Przepakuj do 7Z", "Informacje o pliku"),
                 })
        {
            Loc.SetLanguage(language);
            var menu = MenuModel.Build(ffmpeg, tools, []);
            var titles = menu.SelectMany(g => g.Items).Select(i => i.Title).ToList();
            Check(titles.Contains(title) && titles.Contains(repack), "меню " + language);
            Check(menu.All(g => g.Items[^1].Title == information), "сведения о файле в каждом разделе " + language);
            if (language != "ru") Check(!titles.Any(t => t.Any(c => c is >= 'а' and <= 'я')), "в меню нет непереведённого " + language);
            Check(menu.All(g => g.Items.Count <= 16), "не больше 16 пунктов " + language);
            var targets = menu.SelectMany(g => g.Targets).ToList();
            Check(targets.Distinct().Count() == targets.Count, "у расширения один раздел меню " + language);
            Check(menu.All(g => g.Items.All(i => i.OperationId != "unpack" && !i.OperationId.StartsWith("pack-")))
                && !targets.Contains("*") && !targets.Contains("Directory"), "нет распаковки и упаковки " + language);

            // Короткие названия: те же пункты и расширения, другие только подписи.
            var brief = MenuModel.Build(ffmpeg, tools, [], shortNames: true);
            var pairs = menu.SelectMany(g => g.Targets.SelectMany(t => g.Items.Select(i => t + " " + i.OperationId))).Order().ToList();
            var briefPairs = brief.SelectMany(g => g.Targets.SelectMany(t => g.Items.Select(i => t + " " + i.OperationId))).Order().ToList();
            Check(pairs.SequenceEqual(briefPairs), "короткие названия не меняют действия " + language);
            Check(brief.Select(g => g.Key).Distinct().Count() == brief.Count && brief.All(g => g.Targets.Count == 1), "раздел на расширение " + language);
            string Brief(string extension, string id) => brief.Single(g => g.Targets[0] == extension).Items.Single(i => i.OperationId == id).Title;
            Check(Brief("md", "md-html") == ".md → .html" && Brief("docx", "doc-pdf") == ".docx → .pdf" && Brief("mkv", "mp4") == ".mkv → .mp4"
                && Brief("zip", "repack-wim") == ".zip → .wim" && Brief("tar", "repack-targz") == ".tar → .tar.gz"
                && Brief("svg", "svg-png") == ".svg → .png" && Brief("png", "img-svg") == ".png → .svg"
                && Brief("wav", "to-aac") == ".wav → .m4a" && Brief("xlsx", "calc-pdf") == ".xlsx → .pdf" && Brief("html", "html-md") == ".html → .md",
                "короткие названия " + language);
            // Длинным остаётся только то, у чего результат заранее не один.
            var kept = brief.SelectMany(g => g.Items).Where(i => !i.Title.StartsWith('.')).Select(i => i.OperationId).Distinct().ToList();
            Check(kept.All(id => id is "info" or "extract" or "svg-options" or "vcodec" or "acodec" or "resize" or "compress"
                or "vsettings" or "bitrate" or "asettings" or "iquality" or "iresize" or "isettings"), "без короткого названия: " + string.Join(", ", kept));
        }
        Loc.SetLanguage("ru");
        Check(MenuModel.Build(ffmpeg, tools, ["repack-7z"]).SelectMany(g => g.Items).All(i => i.OperationId != "repack-7z"), "пункт меню отключается");
        var bare = MenuModel.Build(ffmpeg, new Dictionary<ToolId, ToolStatus>(), []);
        Check(bare.Where(g => g.Key.StartsWith("Doc.") || g.Key.StartsWith("Archive.")).All(g => g.Items.All(i => i.OperationId is "info" or "txt-md" or "txt-html")), "без инструментов только то, что умеет сама программа");
        tools[ToolId.SevenZip] = new(ToolId.SevenZip, "x", new Version(23, 1), "");
        tools[ToolId.Inkscape] = new(ToolId.Inkscape, "x", new Version(1, 2), "");
        var limited = MenuModel.Build(ffmpeg, tools, []);
        Check(limited.SelectMany(g => g.Items).All(i => !i.OperationId.StartsWith("repack") && i.OperationId != "img-svg"), "старые версии: нет недоступных пунктов");

        // ---------- Настройки, отложенное применение, закрытие ----------
        Settings.Folder = New("настройки");
        File.WriteAllText(Path.Combine(Settings.Folder, "settings.json"),
            """{"Language":"pl","Theme":"Графит","Accent":"#112233","Transparency":false,"DisabledActions":["mp4"],"SkipReencodeConfirmation":true}""");
        var live = Settings.Load();
        Check(live is { Language: "pl", Theme: "Графит", Transparency: false, WindowTransparency: Settings.DefaultTransparency, TransparencyEnabled: true, TabOutline: false, ShortMenuNames: false, SkipReencodeConfirmation: true }
            && live.DisabledActions.SequenceEqual(["mp4"]), "настройки 1.2.0 читаются");
        var draft = new SettingsDraft(live);
        Check(live.ConfirmDataLoss, "предупреждения о потерях включены по умолчанию");
        Check(!draft.IsDirty && draft.TryClose(() => throw new Exception("не должен спрашивать"), () => false), "без изменений без вопроса");
        draft.Draft.WindowTransparency = 55;
        draft.Draft.ShortMenuNames = true;
        draft.Draft.Language = "en";
        draft.Draft.Accent = null;
        Check(draft.IsDirty && live is { Language: "pl", WindowTransparency: 2, Accent: "#112233" } && Settings.Load().Language == "pl", "до применения ничего не меняется");
        Check(!draft.TryClose(() => CloseAnswer.Cancel, () => throw new Exception()) && draft.IsDirty, "Отмена: окно открыто");
        Check(draft.TryClose(() => CloseAnswer.No, () => throw new Exception()) && live.Language == "pl", "Нет: изменения отброшены");
        Check(!draft.TryClose(() => CloseAnswer.Yes, () => false), "Да с ошибкой: окно открыто");
        live.FfmpegDirectory = "изменено в другом окне";
        Check(draft.TryClose(() => CloseAnswer.Yes, () => { draft.Apply(); return true; }), "Да: применено и закрыто");
        Check(!draft.IsDirty && live is { Language: "en", WindowTransparency: 55, ShortMenuNames: true, Accent: null, FfmpegDirectory: "изменено в другом окне" }, "перенесены только изменения");
        Check(Settings.Load() is { Language: "en", WindowTransparency: 55, ShortMenuNames: true }, "настройки сохраняются между запусками");
        var keep = Settings.Folder;
        var blocked = Path.Combine(work, "это-файл");
        File.WriteAllText(blocked, "x");
        Settings.Folder = blocked;
        draft.Draft.Language = "ru";
        try { draft.Apply(); Check(false, "ошибка записи"); }
        catch (IOException) { Check(draft.IsDirty && draft.Draft.Language == "ru" && live.Language == "en", "при ошибке изменения не потеряны"); }
        Settings.Folder = keep;
        File.WriteAllText(Path.Combine(keep, "settings.json"), """{"WindowTransparency":999,"ConfirmDataLoss":false}""");
        Check(Settings.Load() is { WindowTransparency: 100, ConfirmDataLoss: false }, "прозрачность ограничена, настройка предупреждений читается");
        foreach (var old in new[] { """{"BackgroundTransparency":20,"Mica":false}""", """{"BackgroundTransparency":10,"Mica":true,"Revision":2}""" })
        {
            File.WriteAllText(Path.Combine(keep, "settings.json"), old);
            Check(Settings.Load() is { WindowTransparency: 2, TransparencyEnabled: true }, "новое значение по умолчанию после прошлой сборки: " + old);
        }
        new Settings { TransparencyEnabled = false, WindowTransparency = 10 }.Save();
        Check(Settings.Load() is { WindowTransparency: 10, TransparencyEnabled: false, EffectiveTransparency: 0 }, "выключенная прозрачность сохраняет положение ползунка");
        var storm = new ErrorStorm();
        var stormStart = new DateTime(2027, 1, 1);
        var seen = Enumerable.Range(0, ErrorStorm.Limit).Select(i => storm.Register(stormStart.AddMilliseconds(i), "a")).ToList();
        Check(seen.Count(r => r.Log) == ErrorStorm.Logged && !seen[^2].Storm && seen[^1].Storm, "лавина ошибок интерфейса");
        var rare = new ErrorStorm();
        Check(Enumerable.Range(0, 30).All(i => !rare.Register(stormStart.AddSeconds(i), "a").Storm)
            && !rare.Register(stormStart.AddSeconds(31), "b").Storm, "редкие ошибки не закрывают программу");
        // Пересчёт прежней шкалы: 30% (по умолчанию) — новое значение по умолчанию, остальное выглядит так же.
        foreach (var (old, now) in new[] { (0, 0), (6, 20), (15, 50), (30, 2), (45, 100), (100, 100) })
        {
            File.WriteAllText(Path.Combine(keep, "settings.json"), $$"""{"WindowTransparency":{{old}}}""");
            var moved = Settings.Load();
            Check(moved.WindowTransparency == now && moved.PreviousTransparency is null, $"прозрачность {old} → {moved.WindowTransparency}");
            moved.Save();
            Check(Settings.Load().WindowTransparency == now, "пересчёт выполняется один раз: " + old);
        }
        File.WriteAllText(Path.Combine(keep, "settings.json"), "мусор");
        Check(Settings.Load().Language == "auto" && File.Exists(Path.Combine(keep, "settings.json.bak")), "повреждённые настройки сохранены в .bak");
    }
}
finally
{
    Directory.Delete(root, recursive: true);
}
Console.WriteLine($"Пройдено: {passed}, ошибок: {failures.Count}");
return failures.Count == 0 ? 0 : 1;

sealed class SyncProgress(Action<ConversionProgress> action) : IProgress<ConversionProgress>
{
    public void Report(ConversionProgress value) => action(value);
}

static partial class Program
{
    static string Flat(string kind, string body, string scripts = "")
    {
        var names = new[] { "office", "text", "table", "draw", "script" }
            .Select(n => $"xmlns:{n}=\"urn:oasis:names:tc:opendocument:xmlns:{n}:1.0\"");
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?><office:document " + string.Join(' ', names)
            + " xmlns:svg=\"urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0\" xmlns:xlink=\"http://www.w3.org/1999/xlink\""
            + $" office:version=\"1.3\" office:mimetype=\"application/vnd.oasis.opendocument.{kind}\">{scripts}<office:body>{body}</office:body></office:document>";
    }
}

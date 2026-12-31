// Проверки ядра на сгенерированных файлах. Личные файлы не используются.
using System.Security.Cryptography;
using FFmpegConverter;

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
    Check((FileHandlers.Unavailable(svg, ffmpeg) is null) == ffmpeg.Decoders.Contains("librsvg"), "обработчик SVG");
    foreach (var name in new[] { "a.docx", "a.PDF", "a.7z", "a.zip" })
        Check(FileHandlers.Unavailable(name, ffmpeg) is not null, "объяснение для " + name);
    Check(FileHandlers.Unavailable("a.mp4", ffmpeg) is null, "видео обрабатывается");

    // ---------- Время и темы ----------
    foreach (var (text, value) in new (string, double?)[] { ("", null), ("90", 90), ("1:30", 90), ("0:01:30.5", 90.5), ("2,5", 2.5) })
        Check(Timecode.TryParse(text, out var seconds) && seconds == value, "время " + text);
    foreach (var text in new[] { "a", "-5", "1:99", "1:2:3:4", "1e9", "NaN" })
        Check(!Timecode.TryParse(text, out _), "неверное время " + text);
    Check(Timecode.TryParse(Timecode.Format(3725.5), out var again) && again == 3725.5, "время туда и обратно");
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
        Check(used.Count > 250, "найдено строк: " + used.Count);
        foreach (var (code, _) in Loc.Languages.Where(l => l.Code != Loc.Source))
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
    Check(Loc.T("Отмена") == "Отмена", "русский без словаря");

    foreach (var (path, hash) in originals) Check(Hash(path) == hash, "исходник не изменён: " + Path.GetFileName(path));

    var saved = Environment.GetEnvironmentVariable("PATH");
    Environment.SetEnvironmentVariable("PATH", root);
    Check(await FFmpeg.LocateAsync(Path.Combine(root, "нет такой")) is null, "отсутствие FFmpeg");
    Environment.SetEnvironmentVariable("PATH", saved);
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

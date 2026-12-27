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

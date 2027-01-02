namespace FFmpegConverter;

public sealed class PasswordRequiredException(string message) : Exception(message);

public sealed record ArchiveEntry(string Path, long Size, bool IsFolder, bool IsLink, bool IsEncrypted);

/// <summary>
/// Перепаковка существующего архива в другой формат через 7-Zip: распаковка во временную папку,
/// создание нового архива и его проверка. Исходный архив только читается.
/// </summary>
public sealed class ArchiveHandler : IFileHandler
{
    public static readonly FileOperation[] RepackOperations =
    [
        new("repack-7z", "Перепаковать в 7Z", FileCategory.Archive),
        new("repack-zip", "Перепаковать в ZIP", FileCategory.Archive),
        new("repack-tar", "Перепаковать в TAR", FileCategory.Archive),
        new("repack-targz", "Перепаковать в TAR.GZ", FileCategory.Archive),
        new("repack-wim", "Перепаковать в WIM", FileCategory.Archive),
    ];

    public static bool IsCompressedTar(string path) =>
        new[] { ".tar.gz", ".tar.bz2", ".tar.xz", ".tgz", ".tbz2", ".txz" }
            .Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    private const int MaximumEntries = 200_000;

    public FileCategory Category => FileCategory.Archive;
    public ToolId Tool => ToolId.SevenZip;
    public IReadOnlyList<string> Extensions { get; } = ["zip", "7z", "rar", "tar", "gz", "bz2", "xz", "wim", "iso", "tgz", "tbz2", "txz"];

    public IReadOnlyList<FileOperation> OperationsFor(string path)
    {
        var name = Path.GetFileName(path).ToLowerInvariant();
        var current = name.EndsWith(".tar.gz") || name.EndsWith(".tgz") ? "targz" : FileHandlers.Extension(path);
        return RepackOperations.Where(o => o.Id != "repack-" + current).ToList();
    }

    public IReadOnlyList<string> WarningsFor(ToolTask task) =>
        task.Operation is "repack-tar" or "repack-targz" && !task.Inputs[0].EndsWith(".tar", StringComparison.OrdinalIgnoreCase)
            && !IsCompressedTar(task.Inputs[0])
            ? [Loc.T("TAR не хранит часть свойств других архивов (комментарии, атрибуты Windows).")] : [];

    public static List<string> CreateArguments(string format, int level, string? password, string output)
    {
        if (level is < 0 or > 9) throw new ConversionException(Loc.T("Уровень сжатия должен быть от 0 до 9."));
        var arguments = new List<string> { "a", "-t" + format, "-y", "-bso0", "-bsp1", "-sccUTF-8" };
        // TAR и WIM 7-Zip создаёт без сжатия.
        if (format is not ("tar" or "wim")) arguments.Add("-mx=" + level);
        if (!string.IsNullOrEmpty(password))
        {
            if (format is "tar" or "wim")
                throw new ConversionException(Loc.T("{0} не поддерживает пароль. Выберите 7Z или ZIP.", format.ToUpperInvariant()));
            if (format == "zip" && password.Any(c => c is < ' ' or > '~'))
                throw new ConversionException(Loc.T("Пароль ZIP может содержать только латинские буквы, цифры и знаки. Для других символов выберите 7Z."));
            arguments.Add("-p" + password);
            // 7z шифрует и список имён; в ZIP вместо слабого ZipCrypto используется AES-256.
            arguments.Add(format == "7z" ? "-mhe=on" : "-mem=AES256");
        }
        // «*» — всё содержимое рабочей папки. Имена из архива в командную строку не попадают.
        arguments.AddRange(["--", output, "*"]);
        return arguments;
    }

    public async Task<string> RunAsync(ToolStatus tool, ToolTask task, IProgress<double>? progress, CancellationToken token)
    {
        if (tool.Version is null || tool.Version < ExternalTools.SafeSevenZip)
            throw new ConversionException(Loc.T("Для работы с архивами нужен 7-Zip {0} или новее.", ExternalTools.SafeSevenZip));
        var archive = Path.GetFullPath(task.Inputs[0]);
        if (!File.Exists(archive)) throw new ConversionException(Loc.T("Файл не найден: ") + archive);
        if (OperationsFor(archive).All(o => o.Id != task.Operation))
            throw new ConversionException(Loc.T("Архив уже в этом формате."));
        var format = task.Operation["repack-".Length..];
        var folder = SafeFiles.Folder(task.Folder, archive);
        var stem = Path.GetFileNameWithoutExtension(archive);
        if (stem.EndsWith(".tar", StringComparison.OrdinalIgnoreCase)) stem = stem[..^4];
        stem = string.IsNullOrWhiteSpace(task.Name) ? SafeFiles.Stem(stem, "archive") : task.Name;
        OutputPath.ValidateName(stem);
        var gzip = format == "targz";
        if (gzip) format = "tar";

        var work = Workspace.Create("arc");
        var partial = Path.Combine(folder, $"~ffc-{Guid.NewGuid():N}.partial.{(gzip ? "tar.gz" : format)}");
        try
        {
            var content = Path.Combine(work.FullName, "content");
            Directory.CreateDirectory(content);
            var encrypted = await ExtractToAsync(tool, archive, content, task.Password, Part(progress, 0, 0.5), token);
            if (IsCompressedTar(archive) && Directory.GetFileSystemEntries(content) is [var single] && File.Exists(single))
            {
                var tar = Path.Combine(work.FullName, "content.tar");
                File.Move(single, tar);
                await ExtractToAsync(tool, tar, content, null, null, token);
            }
            token.ThrowIfCancellationRequested();
            if (!Directory.EnumerateFileSystemEntries(content).Any()) throw new ConversionException(Loc.T("Архив пуст."));

            // Защита паролем не должна пропасть при перепаковке.
            var password = encrypted ? task.Password : null;
            // Для TAR.GZ сначала создаётся обычный TAR, затем он сжимается.
            var created = gzip ? Path.Combine(work.FullName, stem + ".tar") : partial;
            var result = await SafeFiles.RunAsync(tool.Path!, CreateArguments(format, task.Level, password, created),
                token, percent: Percent(Part(progress, 0.5, 0.95)), workingDirectory: content);
            // Код 1 — предупреждение (например, файл занят): такой архив неполон и не сохраняется.
            if (result.ExitCode != 0 || !File.Exists(created))
                throw new ConversionException(Loc.T("7-Zip не смог создать архив:") + "\n" + result.Error.Trim());
            await VerifyAsync(tool, created, content, password, token);
            if (gzip)
            {
                var packed = await SafeFiles.RunAsync(tool.Path!, ["a", "-tgzip", "-y", "-bso0", "-bsp1", "-sccUTF-8", "-spd",
                    "-mx=" + Math.Clamp(task.Level, 1, 9), "--", partial, created], token, workingDirectory: work.FullName);
                var check = await SafeFiles.RunAsync(tool.Path!, ["t", "-bso0", "-sccUTF-8", "-spd", "--", partial], token);
                if (packed.ExitCode != 0 || check.ExitCode != 0)
                    throw new ConversionException(Loc.T("7-Zip не смог создать архив:") + "\n" + packed.Error.Trim());
            }
            token.ThrowIfCancellationRequested();
            var output = SafeFiles.Publish(partial, folder, stem, gzip ? ".tar.gz" : "." + format);
            CopyInternetMark(archive, output);
            progress?.Report(1);
            return output;
        }
        finally
        {
            SafeFiles.TryDelete(partial);
            SafeFiles.TryDelete(work.FullName);
        }
    }

    private static IProgress<double>? Part(IProgress<double>? progress, double from, double to) =>
        progress is null ? null : new Scaled(progress, from, to);

    private static Action<double>? Percent(IProgress<double>? progress) => progress is null ? null : progress.Report;

    private sealed class Scaled(IProgress<double> target, double from, double to) : IProgress<double>
    {
        public void Report(double value) => target.Report(from + value * (to - from));
    }

    /// <summary>Новый архив должен открываться и содержать столько же файлов и байт, сколько распаковано.</summary>
    private static async Task VerifyAsync(ToolStatus tool, string archive, string content, string? password, CancellationToken token)
    {
        var test = await SafeFiles.RunAsync(tool.Path!,
            ["t", "-bso0", "-sccUTF-8", "-spd", "-p" + (password ?? ""), "--", archive], token);
        var listed = (await ListAsync(tool, archive, password, token)).Where(e => !e.IsFolder).ToList();
        var files = new DirectoryInfo(content).GetFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 });
        if (test.ExitCode != 0 || listed.Count != files.Length || listed.Sum(e => e.Size) != files.Sum(f => f.Length))
            throw new ConversionException(Loc.T("Проверка нового архива не пройдена. Исходный архив не изменён."));
    }

    /// <summary>Пометка Windows «файл из интернета» переходит с исходного архива на новый.</summary>
    private static void CopyInternetMark(string source, string target)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            if (File.Exists(source + ":Zone.Identifier"))
                File.WriteAllBytes(target + ":Zone.Identifier", File.ReadAllBytes(source + ":Zone.Identifier"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("Не удалось перенести пометку Zone.Identifier", e); // диск без NTFS
        }
    }

    /// <summary>Разбирает вывод «7z l -slt»: всё после строки из дефисов — записи, разделённые пустой строкой.</summary>
    public static List<ArchiveEntry> ParseListing(string output, string fallbackName)
    {
        var lines = output.Replace("\r", "").Split('\n');
        var start = Array.FindIndex(lines, l => l == "----------");
        var entries = new List<ArchiveEntry>();
        if (start < 0) return entries;
        var fields = new Dictionary<string, string>();
        foreach (var line in lines.Skip(start + 1).Append(""))
        {
            if (line.Length > 0)
            {
                var at = line.IndexOf(" =", StringComparison.Ordinal);
                if (at <= 0) continue;
                // Повтор поля означает подделанный вывод (например, перевод строки в имени).
                if (!fields.TryAdd(line[..at], line.Length > at + 3 ? line[(at + 3)..] : ""))
                    throw new ConversionException(Loc.T("Список файлов архива повреждён или подделан."));
                continue;
            }
            if (fields.Count == 0) continue;
            string Get(string key) => fields.GetValueOrDefault(key, "");
            var attributes = Get("Attributes");
            var mode = Get("Mode");
            entries.Add(new ArchiveEntry(
                fields.ContainsKey("Path") ? Get("Path") : fallbackName,
                long.TryParse(Get("Size"), out var size) ? size : 0,
                Get("Folder") == "+" || attributes.StartsWith('D'),
                Get("Symbolic Link").Length > 0 || Get("Hard Link").Length > 0 || mode.StartsWith('l')
                    || attributes.Split(' ').Any(a => a.Length == 10 && a[0] == 'l'),
                Get("Encrypted") == "+"));
            fields.Clear();
        }
        return entries;
    }

    /// <summary>null — путь безопасен, иначе причина отказа.</summary>
    public static string? UnsafePath(string path)
    {
        if (path.Length == 0 || path.Length > 1000 || path[0] is '/' or '\\') return path;
        foreach (var part in path.TrimEnd('/', '\\').Split('/', '\\'))
        {
            if (part == ".") continue;
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ')
                || part.Any(char.IsControl) || part.IndexOfAny([':', '<', '>', '"', '|', '?', '*']) >= 0)
                return path; // сюда же попадают «..», диски «C:» и потоки NTFS «файл:поток»
            var stem = part.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 && stem[..3] is "COM" or "LPT" && char.IsDigit(stem[3]))
                return path;
        }
        return null;
    }

    /// <summary>Проверка всего списка до распаковки: один плохой путь отклоняет весь архив.</summary>
    public static void Validate(IReadOnlyList<ArchiveEntry> entries, long? freeSpace)
    {
        if (entries.Count > MaximumEntries) throw new ConversionException(Loc.T("В архиве слишком много файлов."));
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in entries)
        {
            if (UnsafePath(entry.Path) is { } bad) throw new ConversionException(Loc.T("Опасный путь в архиве: {0}", bad));
            if (entry.IsLink) throw new ConversionException(Loc.T("Архив содержит ссылки и не будет распакован: {0}", entry.Path));
            var normal = string.Join('/', entry.Path.Split('/', '\\').Where(p => p is not ("." or "")));
            if (!entry.IsFolder && !names.Add(normal))
                throw new ConversionException(Loc.T("В архиве есть совпадающие имена: {0}", entry.Path));
            total = entry.Size < 0 || total > long.MaxValue - entry.Size ? long.MaxValue : total + entry.Size;
        }
        if (freeSpace is long free && total > free - 100L * 1024 * 1024)
            throw new ConversionException(Loc.T("Для распаковки не хватает места на диске."));
    }

    private static async Task<List<ArchiveEntry>> ListAsync(ToolStatus tool, string archive, string? password, CancellationToken token)
    {
        // Пустой -p не даёт 7-Zip ждать ввода пароля с клавиатуры.
        var result = await SafeFiles.RunAsync(tool.Path!,
            ["l", "-slt", "-sccUTF-8", "-spd", "-p" + (password ?? ""), "--", archive], token, TimeSpan.FromMinutes(5));
        if (result.ExitCode != 0) throw Failure(result.Error + result.Output, password);
        return ParseListing(result.Output, Path.GetFileNameWithoutExtension(archive));
    }

    private static Exception Failure(string text, string? password) =>
        text.Contains("Wrong password", StringComparison.OrdinalIgnoreCase)
            || text.Contains("encrypted archive", StringComparison.OrdinalIgnoreCase)
            ? new PasswordRequiredException(string.IsNullOrEmpty(password) ? Loc.T("Архив защищён паролем.") : Loc.T("Неверный пароль."))
            : new ConversionException(Loc.T("7-Zip не смог прочитать архив. Он повреждён или не поддерживается."));

    /// <returns>true, если в архиве были зашифрованные записи или задан пароль.</returns>
    private static async Task<bool> ExtractToAsync(ToolStatus tool, string archive, string folder, string? password,
        IProgress<double>? progress, CancellationToken token)
    {
        var entries = await ListAsync(tool, archive, password, token);
        var encrypted = !string.IsNullOrEmpty(password) || entries.Any(e => e.IsEncrypted);
        if (entries.Count == 0) return encrypted;
        if (string.IsNullOrEmpty(password) && entries.Any(e => e.IsEncrypted))
            throw new PasswordRequiredException(Loc.T("Архив защищён паролем."));
        Validate(entries, Converter.FreeSpace(Path.Combine(folder, "x")));

        var arguments = new List<string> { "x", "-y", "-aos", "-spd", "-bso0", "-bsp1", "-sccUTF-8", "-o" + folder, "-p" + (password ?? "") };
        // Пометка «файл из интернета» переносится на извлечённые файлы.
        if (OperatingSystem.IsWindows()) arguments.Add("-snz1");
        arguments.AddRange(["--", archive]);

        using var full = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var watchdog = new Timer(_ =>
        {
            // Размер в заголовках может быть ложным («архивная бомба»): следим за местом на диске.
            if (Converter.FreeSpace(Path.Combine(folder, "x")) < 100L * 1024 * 1024) full.Cancel();
        }, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        try
        {
            var result = await SafeFiles.RunAsync(tool.Path!, arguments, full.Token, percent: p => progress?.Report(p));
            if (result.ExitCode != 0) throw Failure(result.Error, password);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new ConversionException(Loc.T("Для распаковки не хватает места на диске."));
        }
        CheckTree(folder);
        return encrypted;
    }

    /// <summary>Вторая линия защиты: после распаковки в папке не должно быть ссылок.</summary>
    private static void CheckTree(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = 0 };
        foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
        {
            if (item.LinkTarget is not null || item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new ConversionException(Loc.T("Архив содержит ссылки и не будет распакован: {0}", item.Name));
            if (item is DirectoryInfo directory) CheckTree(directory.FullName);
        }
    }
}

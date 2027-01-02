using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace FFmpegConverter;

public enum ToolId { FFmpeg, LibreOffice, SevenZip, Inkscape }

public sealed record ToolInfo(ToolId Id, string Name, string DownloadPage, string[] FileNames, string[] KnownFolders);

/// <summary>Найденный инструмент. Path == null — не установлен.</summary>
public sealed record ToolStatus(ToolId Id, string? Path, Version? Version, string VersionText)
{
    public bool Found => Path is not null;
}

/// <summary>Единое обнаружение внешних программ. Ничего не скачивает и не устанавливает.</summary>
public static partial class ExternalTools
{
    /// <summary>Распаковка разрешена только с этой версии: в более старых есть известные уязвимости разбора архивов.</summary>
    public static readonly Version SafeSevenZip = new(26, 2);
    /// <summary>Для более старого LibreOffice показывается предупреждение о безопасности.</summary>
    public static readonly Version RecommendedLibreOffice = new(26, 8);

    private static string[] ProgramFolders(params string[] relative)
    {
        var roots = new[] { "ProgramW6432", "ProgramFiles", "ProgramFiles(x86)" }
            .Select(Environment.GetEnvironmentVariable).Where(r => !string.IsNullOrEmpty(r)).Distinct();
        // Установка «только для меня» кладёт программы в %LOCALAPPDATA%\Programs.
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (OperatingSystem.IsWindows() && local.Length > 0) roots = roots.Append(System.IO.Path.Combine(local, "Programs"));
        return roots.SelectMany(root => relative.Select(r => System.IO.Path.Combine(root!, r))).ToArray();
    }

    public static ToolInfo Info(ToolId id) => id switch
    {
        ToolId.FFmpeg => new(id, "FFmpeg", "https://ffmpeg.org/download.html", ["ffmpeg.exe", "ffmpeg"], []),
        // soffice.com дожидается конца работы и пишет в консоль, поэтому он первый.
        ToolId.LibreOffice => new(id, "LibreOffice", "https://www.libreoffice.org/download/download-libreoffice/",
            ["soffice.com", "soffice.exe", "soffice"], ProgramFolders(@"LibreOffice\program")),
        ToolId.SevenZip => new(id, "7-Zip", "https://www.7-zip.org/download.html",
            ["7z.exe", "7zz", "7z"], ProgramFolders("7-Zip")),
        _ => new(id, "Inkscape", "https://inkscape.org/release/",
            ["inkscape.com", "inkscape.exe", "inkscape"], ProgramFolders(@"Inkscape\bin")),
    };

    /// <summary>
    /// Порядок: путь пользователя (файл или папка), PATH, стандартные папки установки.
    /// Относительные записи PATH и папка самой программы не используются.
    /// </summary>
    public static IEnumerable<string> Candidates(ToolInfo info, string? configured, string? pathVariable = null)
    {
        var names = info.FileNames.Where(n => OperatingSystem.IsWindows() == n.Contains('.')).ToArray();
        if (!string.IsNullOrWhiteSpace(configured) && System.IO.Path.IsPathFullyQualified(configured))
        {
            if (File.Exists(configured))
            {
                // Принимаются только известные имена программы: выбранный по ошибке exe не запускается.
                var name = System.IO.Path.GetFileName(configured);
                if (info.FileNames.Contains(name, StringComparer.OrdinalIgnoreCase)) yield return configured;
            }
            else
                foreach (var folder in new[] { configured, System.IO.Path.Combine(configured, "program"), System.IO.Path.Combine(configured, "bin") })
                    foreach (var name in names)
                        if (File.Exists(System.IO.Path.Combine(folder, name))) yield return System.IO.Path.Combine(folder, name);
        }
        var folders = (pathVariable ?? Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(info.KnownFolders);
        // pathVariable задают только тесты: тогда реестр компьютера не участвует.
        if (pathVariable is null && OperatingSystem.IsWindows()) folders = folders.Concat(RegisteredFolders(info));
        foreach (var folder in folders.Where(f => System.IO.Path.IsPathFullyQualified(f)))
            foreach (var name in names)
                if (File.Exists(System.IO.Path.Combine(folder, name))) yield return System.IO.Path.Combine(folder, name);
    }

    /// <summary>Что установщики записали в реестр: «App Paths» и папки установленных программ. Только чтение.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static List<string> RegisteredFolders(ToolInfo info)
    {
        var folders = new List<string>();
        void AddWithSubfolders(string? folder)
        {
            folder = folder?.Trim().Trim('"');
            if (string.IsNullOrEmpty(folder)) return;
            folders.AddRange([folder, System.IO.Path.Combine(folder, "bin"), System.IO.Path.Combine(folder, "program")]);
        }
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                foreach (var name in info.FileNames.Where(n => n.EndsWith(".exe", StringComparison.Ordinal)))
                {
                    using var path = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + name);
                    if ((path?.GetValue("") as string)?.Trim('"') is { Length: > 0 } file)
                        folders.Add(System.IO.Path.GetDirectoryName(file) ?? "");
                }
                foreach (var key in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                             @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                {
                    using var uninstall = root.OpenSubKey(key);
                    foreach (var program in uninstall?.GetSubKeyNames() ?? [])
                    {
                        using var entry = uninstall!.OpenSubKey(program);
                        if ((entry?.GetValue("DisplayName") as string)?.StartsWith(info.Name, StringComparison.OrdinalIgnoreCase) == true && entry is not null)
                            AddWithSubfolders(entry.GetValue("InstallLocation") as string);
                    }
                }
            }
            catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException)
            {
                Log.Error("Не удалось прочитать реестр при поиске " + info.Name, e);
            }
        }
        return folders;
    }

    public static async Task<ToolStatus> LocateAsync(ToolId id, string? configured, CancellationToken token = default,
        string? pathVariable = null)
    {
        var info = Info(id);
        foreach (var path in Candidates(info, configured, pathVariable))
        {
            try
            {
                string[] arguments = id == ToolId.SevenZip ? [] : ["--version"];
                var result = await SafeFiles.RunAsync(path, arguments, token, TimeSpan.FromSeconds(30));
                var match = VersionPattern(id).Match(result.Output + "\n" + result.Error);
                if (result.ExitCode != 0 || !match.Success)
                {
                    Log.Error($"{info.Name}: не распознана версия у {path} (код {result.ExitCode})");
                    continue;
                }
                Log.Info($"{info.Name}: {path}, {match.Value.Trim()}");
                return new(id, path, Version.Parse(match.Groups[1].Value), match.Value.Trim());
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or ConversionException or IOException)
            {
                // Файл не запускается: записываем причину и пробуем следующий.
                Log.Error($"{info.Name}: не запускается {path}", e);
            }
        }
        Log.Info(info.Name + ": не найден");
        return new(id, null, null, "");
    }

    private static Regex VersionPattern(ToolId id) => id switch
    {
        ToolId.LibreOffice => LibreOfficeVersion(),
        ToolId.SevenZip => SevenZipVersion(),
        _ => InkscapeVersion(),
    };

    [GeneratedRegex(@"LibreOffice(?:Dev)? (\d+\.\d+(?:\.\d+)*)")] private static partial Regex LibreOfficeVersion();
    [GeneratedRegex(@"7-Zip(?: \([a-z]\))?(?: \[\d+\])? (\d+\.\d+)")] private static partial Regex SevenZipVersion();
    [GeneratedRegex(@"Inkscape (\d+\.\d+(?:\.\d+)?)")] private static partial Regex InkscapeVersion();

    /// <summary>Что умеет найденный инструмент — для окна настроек.</summary>
    public static string Capabilities(ToolStatus tool) => !tool.Found ? "" : tool.Id switch
    {
        ToolId.LibreOffice => Loc.T("Документы, таблицы и презентации: PDF и форматы Office и OpenDocument.")
            + (tool.Version < RecommendedLibreOffice ? "\n⚠ " + Loc.T("Версия устарела. Обновите LibreOffice ради исправлений безопасности.") : ""),
        ToolId.SevenZip => tool.Version < SafeSevenZip
            ? Loc.T("Для работы с архивами нужен 7-Zip {0} или новее.", SafeSevenZip)
            : Loc.T("Перепаковка архивов в 7Z, ZIP, TAR и WIM."),
        ToolId.Inkscape => InkscapeHandler.CanTrace(tool)
            ? Loc.T("SVG → PNG и векторизация PNG/JPG в SVG.")
            : Loc.T("SVG → PNG.") + " " + Loc.T("Для векторизации нужен Inkscape {0} или новее.", InkscapeHandler.TraceVersion),
        _ => "",
    };
}

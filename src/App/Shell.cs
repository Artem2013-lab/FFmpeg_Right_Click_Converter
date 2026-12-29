using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FFmpegConverter.App;

/// <summary>Установка в профиль пользователя и классическое контекстное меню (только HKCU).</summary>
public static class Shell
{
    private const string Verb = "FFmpegConverter";
    private const string Classes = @"Software\Classes\";
    /// <summary>Все файлы программы. Копируются и удаляются только они — по точным именам.</summary>
    private static readonly string[] ProgramFiles =
    [
        "FFmpegConverter.exe", "FFmpegConverter.dll", "FFmpegConverter.Core.dll",
        "FFmpegConverter.deps.json", "FFmpegConverter.runtimeconfig.json",
    ];
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Verb;

    public static string InstallFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "FFmpegConverter");

    private static (string Name, MediaKind Kind, string[] Extensions)[] Groups =>
    [
        ("Video", MediaKind.Video, MediaInfo.VideoExtensions),
        ("Audio", MediaKind.Audio, MediaInfo.AudioExtensions),
        ("Image", MediaKind.Image, MediaInfo.ImageExtensions),
        ("Svg", MediaKind.Image, MediaInfo.VectorExtensions),
    ];

    private static string InstalledExe => Path.Combine(InstallFolder, "FFmpegConverter.exe");

    public static bool IsInstalled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return key is not null && File.Exists(InstalledExe);
        }
    }

    public static bool RunsInstalledCopy =>
        IsInstalled && Environment.ProcessPath is { } current && OutputPath.Same(current, InstalledExe);

    public static void Install(FFmpeg ffmpeg, IReadOnlyCollection<string> disabled)
    {
        var exe = CopyProgram();
        WriteMenu(exe, ffmpeg, disabled);
        using (var uninstall = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            uninstall.SetValue("DisplayName", "FFmpeg Right-Click Converter");
            uninstall.SetValue("DisplayIcon", exe);
            uninstall.SetValue("DisplayVersion", typeof(Shell).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");
            uninstall.SetValue("InstallLocation", InstallFolder);
            uninstall.SetValue("UninstallString", $"\"{exe}\" --uninstall");
            uninstall.SetValue("NoModify", 1, RegistryValueKind.DWord);
            uninstall.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        Shortcut.Create(exe);
        NotifyExplorer();
    }

    /// <summary>Переписывает только пункты меню уже установленной программы.</summary>
    public static void RefreshMenu(FFmpeg ffmpeg, IReadOnlyCollection<string> disabled)
    {
        // Только сама установленная копия: другая версия могла бы записать пункты, которых та не знает.
        if (!RunsInstalledCopy) return;
        WriteMenu(InstalledExe, ffmpeg, disabled);
        NotifyExplorer();
    }

    private static void WriteMenu(string exe, FFmpeg ffmpeg, IReadOnlyCollection<string> disabled)
    {
        RemoveMenu();
        foreach (var (name, kind, extensions) in Groups)
        {
            var vector = name == "Svg";
            if (vector && FileHandlers.Unavailable("x.svg", ffmpeg) is not null) continue;
            // Быстрые пункты только для форматов, которые умеет эта сборка FFmpeg; для SVG — только PNG.
            var operations = Presets.Operations.Where(o => o.Kind == kind && !disabled.Contains(o.Id)
                && (!vector || o.Id == "png")
                && (o.Format is null || Presets.IsAvailable(Presets.Get(o.Format), ffmpeg))).ToList();
            if (operations.Count == 0) continue;

            var menu = $"{Verb}.Menu.{name}";
            for (var index = 0; index < operations.Count; index++)
            {
                var operation = operations[index];
                using var key = Registry.CurrentUser.CreateSubKey($@"{Classes}{menu}\shell\{index:00}_{operation.Id}");
                key.SetValue("MUIVerb", Loc.T(operation.Title));
                key.SetValue("MultiSelectModel", "Player");
                using var command = key.CreateSubKey("command");
                command.SetValue("", $"\"{exe}\" --op {operation.Id} \"%1\"");
            }
            foreach (var extension in extensions)
            {
                using var key = Registry.CurrentUser.CreateSubKey(VerbKey(extension));
                key.SetValue("MUIVerb", "FFmpeg Converter");
                key.SetValue("Icon", $"\"{exe}\",0");
                key.SetValue("ExtendedSubCommandsKey", menu);
                key.SetValue("MultiSelectModel", "Player");
            }
        }
    }

    public static void Uninstall()
    {
        RemoveMenu();
        Shortcut.Remove();
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        NotifyExplorer();

        if (File.Exists(Path.Combine(Settings.Folder, "settings.json")))
            File.Delete(Path.Combine(Settings.Folder, "settings.json"));
        if (Directory.Exists(Settings.Folder) && !Directory.EnumerateFileSystemEntries(Settings.Folder).Any())
            Directory.Delete(Settings.Folder);
    }

    /// <summary>Вызывается последним действием перед выходом из программы.</summary>
    public static void RemoveFilesAfterExit()
    {
        if (!Directory.Exists(InstallFolder)) return;
        // Запущенный exe не может удалить себя, поэтому это делает отложенная команда после выхода.
        // Путь передаётся переменной окружения: он не становится частью текста команды.
        // ping (пауза) вызывается по полному пути, а рабочая папка — System32: подброшенный ping.exe не запустится.
        var files = string.Join(' ', ProgramFiles.Select(name => $"\"%FFC_DIR%\\{name}\""));
        var cleanup = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Environment.SystemDirectory,
            // rmdir без /s удалит папку, только если в ней не осталось посторонних файлов.
            Arguments = $"/d /v:off /c \"\"%SystemRoot%\\System32\\ping.exe\" -n 6 127.0.0.1 >nul & del /q {files} & rmdir \"%FFC_DIR%\"\"",
        };
        cleanup.Environment["FFC_DIR"] = InstallFolder;
        Process.Start(cleanup);
    }

    private static string VerbKey(string extension) => $@"{Classes}SystemFileAssociations\.{extension}\shell\{Verb}";

    private static void RemoveMenu()
    {
        foreach (var (name, _, extensions) in Groups)
        {
            Registry.CurrentUser.DeleteSubKeyTree($"{Classes}{Verb}.Menu.{name}", throwOnMissingSubKey: false);
            foreach (var extension in extensions)
                Registry.CurrentUser.DeleteSubKeyTree(VerbKey(extension), throwOnMissingSubKey: false);
        }
    }

    private static string CopyProgram()
    {
        var target = Path.Combine(InstallFolder, "FFmpegConverter.exe");
        var current = Environment.ProcessPath ?? throw new ConversionException(Loc.T("Не удалось определить путь программы."));
        if (OutputPath.Same(current, target)) return target;
        if (!Path.GetFileName(current).Equals("FFmpegConverter.exe", StringComparison.OrdinalIgnoreCase))
            throw new ConversionException(Loc.T("Запустите установку из FFmpegConverter.exe."));

        Directory.CreateDirectory(InstallFolder);
        // Один exe (автономная сборка) или exe с DLL (обычная сборка).
        var source = Path.GetDirectoryName(current)!;
        foreach (var name in ProgramFiles)
        {
            var file = Path.Combine(source, name);
            if (File.Exists(file)) File.Copy(file, Path.Combine(InstallFolder, name), overwrite: true);
            else File.Delete(Path.Combine(InstallFolder, name)); // остаток прежней сборки другого вида
        }
        return target;
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    private static void NotifyExplorer() => SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
}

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

    private static string CurrentVersion => typeof(Shell).Assembly.GetName().Version?.ToString(3) ?? "2.1.0";

    public static void Install(FFmpeg? ffmpeg, IReadOnlyDictionary<ToolId, ToolStatus> tools, IReadOnlyCollection<string> disabled,
        bool shortNames, IProgress<(int, string)>? progress = null)
    {
        progress?.Report((10, Loc.T("Копирование файлов программы…")));
        var exe = CopyProgram();
        progress?.Report((45, Loc.T("Запись контекстного меню…")));
        WriteMenu(exe, MenuModel.Build(ffmpeg, tools, disabled, shortNames));
        progress?.Report((80, Loc.T("Регистрация программы в Windows…")));
        using (var uninstall = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            uninstall.SetValue("DisplayName", "FFmpeg Right-Click Converter");
            uninstall.SetValue("DisplayIcon", exe);
            uninstall.SetValue("DisplayVersion", CurrentVersion);
            uninstall.SetValue("InstallLocation", InstallFolder);
            uninstall.SetValue("UninstallString", $"\"{exe}\" --uninstall");
            uninstall.SetValue("NoModify", 1, RegistryValueKind.DWord);
            uninstall.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
    }

    /// <summary>Ярлык создаётся через COM, поэтому вызывается из потока интерфейса.</summary>
    public static void FinishInstall()
    {
        Shortcut.Create(InstalledExe);
        NotifyExplorer();
    }

    /// <summary>
    /// Переписывает пункты меню установленной программы (язык, состав). Можно из любой копии той же версии.
    /// </summary>
    /// <returns>false — установлена другая версия, меню не тронуто.</returns>
    public static bool RefreshMenu(FFmpeg? ffmpeg, IReadOnlyDictionary<ToolId, ToolStatus> tools,
        IReadOnlyCollection<string> disabled, bool shortNames)
    {
        if (!IsInstalled) return true;
        using (var key = Registry.CurrentUser.OpenSubKey(UninstallKey))
            if (key?.GetValue("DisplayVersion") as string != CurrentVersion) return false;
        WriteMenu(InstalledExe, MenuModel.Build(ffmpeg, tools, disabled, shortNames));
        NotifyExplorer();
        return true;
    }

    private static void WriteMenu(string exe, IReadOnlyList<MenuGroup> groups)
    {
        RemoveMenu();
        foreach (var group in groups)
        {
            var menu = $"{Verb}.Menu.{group.Key}";
            for (var index = 0; index < group.Items.Count; index++)
            {
                var item = group.Items[index];
                using var key = Registry.CurrentUser.CreateSubKey($@"{Classes}{menu}\shell\{index:00}_{item.OperationId}");
                key.SetValue("MUIVerb", item.Title);
                key.SetValue("MultiSelectModel", "Player");
                using var command = key.CreateSubKey("command");
                command.SetValue("", $"\"{exe}\" --op {item.OperationId} \"%1\"");
            }
            foreach (var target in group.Targets)
            {
                using var key = Registry.CurrentUser.CreateSubKey(VerbKey(target));
                key.SetValue("MUIVerb", group.Title);
                key.SetValue("Icon", $"\"{exe}\",0");
                key.SetValue("ExtendedSubCommandsKey", menu);
                key.SetValue("MultiSelectModel", "Player");
            }
        }
    }

    public static void Uninstall(bool removeSettings, Action<int, string>? step = null)
    {
        step?.Invoke(15, Loc.T("Удаление пунктов контекстного меню…"));
        RemoveMenu();
        step?.Invoke(55, Loc.T("Удаление ярлыка и записи о программе…"));
        Shortcut.Remove();
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        NotifyExplorer();
        step?.Invoke(85, Loc.T("Удаление файлов программы и настроек…"));

        if (!removeSettings) return;
        foreach (var name in new[] { "log.txt", "log.old.txt" })
            if (File.Exists(Path.Combine(Log.Folder, name))) File.Delete(Path.Combine(Log.Folder, name));
        foreach (var folder in new[] { Log.Folder, Path.GetDirectoryName(Log.Folder)! })
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        foreach (var name in new[] { "settings.json", "settings.json.tmp", "settings.json.bak" })
            if (File.Exists(Path.Combine(Settings.Folder, name))) File.Delete(Path.Combine(Settings.Folder, name));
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

    private static string VerbKey(string target) => $@"{Classes}SystemFileAssociations\.{target}\shell\{Verb}";

    // Пункт «TAR» из 2.1.0-предварительной для любых файлов и папок: удаляется при обновлении.
    private static string PackVerbKey(string target) => $@"{Classes}{target}\shell\{Verb}.Tar";

    private static void RemoveMenu()
    {
        using (var classes = Registry.CurrentUser.OpenSubKey(Classes.TrimEnd('\\'), writable: true))
            foreach (var name in classes?.GetSubKeyNames().Where(n => n.StartsWith(Verb + ".Menu.")).ToList() ?? [])
                classes!.DeleteSubKeyTree(name, throwOnMissingSubKey: false);
        var targets = MediaInfo.VideoExtensions.Concat(MediaInfo.AudioExtensions).Concat(MediaInfo.ImageExtensions)
            .Concat(MediaInfo.VectorExtensions).Concat(FileHandlers.All.SelectMany(h => h.Extensions))
            .Distinct();
        foreach (var target in targets)
            Registry.CurrentUser.DeleteSubKeyTree(VerbKey(target), throwOnMissingSubKey: false);
        foreach (var target in new[] { "*", "Directory" })
            Registry.CurrentUser.DeleteSubKeyTree(PackVerbKey(target), throwOnMissingSubKey: false);
        // Пункты «архивировать» из черновых сборок 2.0.0 больше не используются.
        foreach (var target in new[] { "*", "Directory" })
            Registry.CurrentUser.DeleteSubKeyTree($@"{Classes}{target}\shell\{Verb}.Archive", throwOnMissingSubKey: false);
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

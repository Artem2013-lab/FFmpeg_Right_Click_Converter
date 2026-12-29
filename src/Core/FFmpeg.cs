using System.Diagnostics;
using System.Text;

namespace FFmpegConverter;

public sealed class ConversionException(string message) : Exception(message);

/// <summary>Найденные ffmpeg/ffprobe и возможности конкретной сборки.</summary>
public sealed class FFmpeg
{
    public required string FfmpegPath { get; init; }
    public required string FfprobePath { get; init; }
    public required string Version { get; init; }
    public required IReadOnlySet<string> Encoders { get; init; }
    public required IReadOnlySet<string> Muxers { get; init; }
    public IReadOnlySet<string> Decoders { get; init; } = new HashSet<string>();

    private static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    /// <summary>
    /// Порядок поиска: указанная папка, PATH, ссылки winget, подпапка ffmpeg\bin рядом с программой.
    /// Саму папку программы не проверяем: при запуске из «Загрузок» там мог бы оказаться подброшенный ffmpeg.exe.
    /// </summary>
    public static async Task<FFmpeg?> LocateAsync(string? configuredDirectory, CancellationToken token = default)
    {
        var folders = new List<string>();
        if (!string.IsNullOrWhiteSpace(configuredDirectory))
        {
            folders.Add(configuredDirectory);
            folders.Add(Path.Combine(configuredDirectory, "bin"));
        }
        folders.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (OperatingSystem.IsWindows())
            // Проводник может не видеть свежий PATH сразу после установки через winget.
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "WinGet", "Links"));
        folders.Add(Path.Combine(AppContext.BaseDirectory, "ffmpeg", "bin"));

        foreach (var folder in folders)
        {
            // Относительные записи PATH пропускаются: нельзя запускать exe из случайной текущей папки.
            if (!Path.IsPathFullyQualified(folder)) continue;
            var ffmpeg = Path.Combine(folder, Exe("ffmpeg"));
            var ffprobe = Path.Combine(folder, Exe("ffprobe"));
            if (!File.Exists(ffmpeg) || !File.Exists(ffprobe)) continue;
            try
            {
                var version = await RunAsync(ffmpeg, ["-hide_banner", "-version"], token);
                var probe = await RunAsync(ffprobe, ["-hide_banner", "-version"], token);
                if (version.ExitCode != 0 || probe.ExitCode != 0) continue;
                var encoders = await RunAsync(ffmpeg, ["-hide_banner", "-encoders"], token);
                var muxers = await RunAsync(ffmpeg, ["-hide_banner", "-muxers"], token);
                var decoders = await RunAsync(ffmpeg, ["-hide_banner", "-decoders"], token);
                var available = ParseList(encoders.Output);
                await RemoveBrokenHardwareAsync(ffmpeg, available, token);
                return new FFmpeg
                {
                    FfmpegPath = ffmpeg,
                    FfprobePath = ffprobe,
                    Version = version.Output.Split('\n')[0].Trim(),
                    Encoders = available,
                    Muxers = ParseList(muxers.Output),
                    Decoders = ParseList(decoders.Output),
                };
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Файл не запускается (чужая архитектура, блокировка): пробуем следующую папку.
            }
        }
        return null;
    }

    // Строки списков имеют вид " V....D libx264  описание" после разделителя из дефисов.
    private static HashSet<string> ParseList(string text)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var started = false;
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("--")) { started = true; continue; }
            if (!started) continue;
            var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
                foreach (var name in parts[1].Split(',')) result.Add(name);
        }
        return result;
    }

    // Аппаратный кодировщик бывает в списке сборки, но не работает на этом ПК: проверяем пробным запуском.
    private static async Task RemoveBrokenHardwareAsync(string ffmpeg, HashSet<string> encoders, CancellationToken token)
    {
        var hardware = encoders.Where(e => e.EndsWith("_nvenc") || e.EndsWith("_qsv") || e.EndsWith("_amf")).ToList();
        var results = await Task.WhenAll(hardware.Select(e => RunAsync(ffmpeg,
            ["-hide_banner", "-v", "error", "-f", "lavfi", "-i", "color=size=640x360:rate=25",
             "-frames:v", "5", "-pix_fmt", "yuv420p", "-c:v", e, "-f", "null", "-"], token)));
        for (var i = 0; i < hardware.Count; i++)
            if (results[i].ExitCode != 0) encoders.Remove(hardware[i]);
    }

    public static ProcessStartInfo StartInfo(string file, IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        // ArgumentList сам экранирует пробелы и спецсимволы; командная строка не склеивается.
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        return info;
    }

    public static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        string file, IEnumerable<string> arguments, CancellationToken token)
    {
        using var process = Process.Start(StartInfo(file, arguments))
            ?? throw new ConversionException(Loc.T("Не удалось запустить {0}", file));
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(token);
        var error = process.StandardError.ReadToEndAsync(token);
        try
        {
            await process.WaitForExitAsync(token);
            return (process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
    }
}

using System.Text.RegularExpressions;

namespace FFmpegConverter;

/// <summary>Временные папки задач: по умолчанию в системной временной папке, можно выбрать другую.</summary>
public static partial class Workspace
{
    /// <summary>null или пустая строка — системная временная папка.</summary>
    public static string? Root { get; set; }

    private static string Current => string.IsNullOrWhiteSpace(Root) ? Path.GetTempPath() : Root;

    public static DirectoryInfo Create(string kind)
    {
        if (!Path.IsPathFullyQualified(Current) || !Directory.Exists(Current))
            throw new ConversionException(Loc.T("Временная папка не найдена: ") + Current);
        return Directory.CreateDirectory(Path.Combine(Current, $"ffc-{kind}-{Guid.NewGuid():N}"));
    }

    /// <summary>Убирает папки, оставшиеся после аварийного завершения. Удаляются только свои имена.</summary>
    public static void RemoveStale(TimeSpan age)
    {
        foreach (var root in new[] { Path.GetTempPath(), Current }.Distinct())
        {
            try
            {
                if (!Directory.Exists(root)) continue;
                foreach (var folder in new DirectoryInfo(root).EnumerateDirectories("ffc-*"))
                    if (OwnName().IsMatch(folder.Name) && folder.LinkTarget is null
                        && DateTime.UtcNow - folder.LastWriteTimeUtc > age)
                        SafeFiles.TryDelete(folder.FullName);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Error("Не удалось очистить временную папку " + root, e);
            }
        }
    }

    [GeneratedRegex("^ffc-(doc|svg|arc)-[0-9a-f]{32}$")]
    private static partial Regex OwnName();
}

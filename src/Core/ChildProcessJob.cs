using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FFmpegConverter;

/// <summary>
/// Windows Job Object: если программа завершится аварийно или её закроют из диспетчера задач,
/// Windows сама остановит запущенный ею FFmpeg.
/// </summary>
internal static class ChildProcessJob
{
    private const int ExtendedLimitInformation = 9;
    private const uint KillOnJobClose = 0x2000;

    // Дескриптор намеренно не закрывается: его закроет Windows при завершении программы.
    private static readonly Lazy<IntPtr> Job = new(Create);

    public static void Attach(Process process)
    {
        LowerPriority(process);
        if (!OperatingSystem.IsWindows() || Job.Value == IntPtr.Zero) return;
        // Неудача не мешает конвертации: обычная отмена всё равно завершает процесс.
        try { AssignProcessToJobObject(Job.Value, process.Handle); }
        catch (InvalidOperationException) { } // процесс уже успел завершиться
    }

    // Тяжёлые инструменты не должны отнимать процессор у интерфейса и остальной системы.
    private static void LowerPriority(Process process)
    {
        try { process.PriorityClass = ProcessPriorityClass.BelowNormal; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log.Info("Приоритет процесса не изменён: " + e.Message);
        }
    }

    private static IntPtr Create()
    {
        var job = CreateJobObjectW(IntPtr.Zero, null);
        if (job == IntPtr.Zero) return job;
        var limits = new ExtendedLimits { Basic = { LimitFlags = KillOnJobClose } };
        return SetInformationJobObject(job, ExtendedLimitInformation, ref limits, Marshal.SizeOf<ExtendedLimits>())
            ? job : IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public IoCounters Io;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32.dll")]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimits info, int length);

    [DllImport("kernel32.dll")]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
}

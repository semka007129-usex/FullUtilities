using System.Runtime.InteropServices;
using FullUtilities.Services.Security;
using Microsoft.Win32;

namespace FullUtilities.Services.SystemInfo;

public sealed record PerfSnapshot(
    double Cpu, double RamPercent, long RamUsed, long RamTotal, long Committed, long CommitLimit,
    double DiskActive, double DiskRead, double DiskWrite,
    double NetReceive, double NetSend, double Gpu,
    int Processes, int Threads, int Handles, TimeSpan Uptime);

/// <summary>
/// Общая производительность системы. ЦП и память — через функции ядра, диск, сеть и
/// видеокарта — через счётчики производительности Windows (PDH, английские имена работают в любой локализации).
/// </summary>
public sealed class PerfMonitor : IDisposable
{
    private readonly SystemLoad _load = new();
    private IntPtr _query;
    private IntPtr _diskIdle, _diskRead, _diskWrite, _netIn, _netOut, _gpu;

    public static string CpuName { get; } = ReadCpuName();
    public static int LogicalProcessors => Environment.ProcessorCount;

    public PerfMonitor()
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0) { _query = IntPtr.Zero; return; }
        _diskIdle = Add(@"\PhysicalDisk(_Total)\% Idle Time");
        _diskRead = Add(@"\PhysicalDisk(_Total)\Disk Read Bytes/sec");
        _diskWrite = Add(@"\PhysicalDisk(_Total)\Disk Write Bytes/sec");
        _netIn = Add(@"\Network Interface(*)\Bytes Received/sec");
        _netOut = Add(@"\Network Interface(*)\Bytes Sent/sec");
        _gpu = Add(@"\GPU Engine(*)\Utilization Percentage");
        PdhCollectQueryData(_query);
        _load.Sample();
    }

    private IntPtr Add(string path) =>
        PdhAddEnglishCounter(_query, path, IntPtr.Zero, out var c) == 0 ? c : IntPtr.Zero;

    public PerfSnapshot Sample()
    {
        _load.Sample();
        if (_query != IntPtr.Zero) PdhCollectQueryData(_query);

        var perf = new PERFORMANCE_INFORMATION { cb = (uint)Marshal.SizeOf<PERFORMANCE_INFORMATION>() };
        GetPerformanceInfo(ref perf, perf.cb);
        var page = (long)perf.PageSize;

        // Видеокарта: суммируем загрузку 3D-движков всех процессов, как Диспетчер задач
        var gpu = Math.Min(100, Array(_gpu).Where(x => x.Name.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase)).Sum(x => x.Value));
        var idle = Single(_diskIdle);

        return new PerfSnapshot(
            _load.CpuPercent, _load.RamPercent,
            (long)(_load.RamUsedGb * 1073741824), (long)(_load.RamTotalGb * 1073741824),
            (long)perf.CommitTotal * page, (long)perf.CommitLimit * page,
            double.IsNaN(idle) ? 0 : Math.Clamp(100 - idle, 0, 100), Safe(Single(_diskRead)), Safe(Single(_diskWrite)),
            Array(_netIn).Where(x => !IsVirtualNic(x.Name)).Sum(x => x.Value),
            Array(_netOut).Where(x => !IsVirtualNic(x.Name)).Sum(x => x.Value),
            gpu, (int)perf.ProcessCount, (int)perf.ThreadCount, (int)perf.HandleCount,
            BootInfo.Uptime);
    }

    private static double Safe(double v) => double.IsNaN(v) ? 0 : v;

    private static bool IsVirtualNic(string name) =>
        name.Contains("isatap", StringComparison.OrdinalIgnoreCase) || name.Contains("Loopback", StringComparison.OrdinalIgnoreCase);

    private static double Single(IntPtr counter)
    {
        if (counter == IntPtr.Zero) return double.NaN;
        return PdhGetFormattedCounterValue(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, out _, out var v) == 0 && v.CStatus == 0
            ? v.Value : double.NaN;
    }

    private static List<(string Name, double Value)> Array(IntPtr counter)
    {
        var list = new List<(string, double)>();
        if (counter == IntPtr.Zero) return list;
        uint size = 0;
        var r = PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out var count, IntPtr.Zero);
        if (r != PDH_MORE_DATA || size == 0) return list;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out count, buffer) != 0) return list;
            var itemSize = IntPtr.Size + 16;
            for (var i = 0; i < count; i++)
            {
                var ptr = buffer + i * itemSize;
                var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(ptr)) ?? "";
                var status = (uint)Marshal.ReadInt32(ptr + IntPtr.Size);
                var value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(ptr + IntPtr.Size + 8));
                if (status == 0 && !double.IsNaN(value)) list.Add((name, value));
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
        return list;
    }

    private static string ReadCpuName()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var name = (k?.GetValue("ProcessorNameString") as string)?.Trim();
            var mhz = k?.GetValue("~MHz") is int m ? m : 0;
            return mhz > 0 ? $"{name} · {mhz / 1000.0:0.00} GHz" : name ?? "CPU";
        }
        catch { return "CPU"; }
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        _query = IntPtr.Zero;
    }

    // ---------------- Win32 ----------------

    private const uint PDH_FMT_DOUBLE = 0x00000200;
    private const uint PDH_FMT_NOCAP100 = 0x00008000;
    private const int PDH_MORE_DATA = unchecked((int)0x800007D2);

    [StructLayout(LayoutKind.Explicit)]
    private struct PDH_FMT_COUNTERVALUE
    {
        [FieldOffset(0)] public uint CStatus;
        [FieldOffset(8)] public double Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhOpenQuery(string? source, IntPtr user, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern int PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll")]
    private static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PDH_FMT_COUNTERVALUE value);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr buffer);

    [DllImport("pdh.dll")]
    private static extern int PdhCloseQuery(IntPtr query);

    [StructLayout(LayoutKind.Sequential)]
    private struct PERFORMANCE_INFORMATION
    {
        public uint cb;
        public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache,
            KernelTotal, KernelPaged, KernelNonpaged, PageSize;
        public uint HandleCount, ProcessCount, ThreadCount;
    }

    [DllImport("psapi.dll")]
    private static extern bool GetPerformanceInfo(ref PERFORMANCE_INFORMATION info, uint size);
}

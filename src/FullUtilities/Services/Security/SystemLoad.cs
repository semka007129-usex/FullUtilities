using System.Runtime.InteropServices;

namespace FullUtilities.Services.Security;

public enum LoadState { Good, Medium, Bad }

/// <summary>Текущая нагрузка на компьютер: процессор и оперативная память.</summary>
public sealed class SystemLoad
{
    private long _idle, _kernel, _user;

    public double CpuPercent { get; private set; }
    public double RamPercent { get; private set; }
    public double RamUsedGb { get; private set; }
    public double RamTotalGb { get; private set; }

    public LoadState State => Math.Max(CpuPercent, RamPercent) switch
    {
        < 60 => LoadState.Good,
        < 85 => LoadState.Medium,
        _ => LoadState.Bad,
    };

    public string StateText => State switch
    {
        LoadState.Good => L.T("Хорошее"),
        LoadState.Medium => L.T("Среднее"),
        _ => L.T("Плохое"),
    };

    /// <summary>Обновляет показатели (процессор — по разнице с прошлым вызовом).</summary>
    public void Sample()
    {
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var di = idle - _idle;
            var dt = kernel - _kernel + (user - _user); // время ядра включает простой
            if (_kernel != 0 && dt > 0) CpuPercent = Math.Clamp(100.0 * (dt - di) / dt, 0, 100);
            (_idle, _kernel, _user) = (idle, kernel, user);
        }

        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref mem))
        {
            RamPercent = mem.dwMemoryLoad;
            RamTotalGb = mem.ullTotalPhys / 1073741824.0;
            RamUsedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / 1073741824.0;
        }
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }
}

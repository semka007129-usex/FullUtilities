using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace FullUtilities.Services.SystemInfo;

/// <summary>Снимок одного процесса.</summary>
public sealed class ProcInfo
{
    public int Pid { get; init; }
    public required string Name { get; init; }
    public string? Path { get; init; }
    public string? Description { get; init; }
    public string User { get; init; } = "";
    public int SessionId { get; init; }
    public double Cpu { get; init; }
    public long Memory { get; init; }
    public long PeakMemory { get; init; }
    public int Threads { get; init; }
    public int Handles { get; init; }
    public int PriorityClass { get; init; }
    public DateTime? StartTime { get; init; }
    public TimeSpan CpuTime { get; init; }
    public long IoRead { get; init; }
    public long IoWrite { get; init; }
    public double DiskRate { get; init; }
    public string? WindowTitle { get; init; }
    public bool HasWindow => WindowTitle is not null;
    public string DisplayName => string.IsNullOrWhiteSpace(Description) ? Name : Description!;
}

/// <summary>
/// Периодический сбор сведений о процессах (как Диспетчер задач): загрузка ЦП считается
/// по разнице процессорного времени между снимками, диск — по счётчикам ввода-вывода.
/// </summary>
public sealed class ProcessSampler
{
    private readonly Dictionary<int, (long Cpu, long Io, long Ticks)> _prev = [];
    private readonly Dictionary<string, string?> _descriptions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _users = [];

    public List<ProcInfo> Sample()
    {
        var now = Stopwatch.GetTimestamp();
        var cores = Environment.ProcessorCount;
        var windows = VisibleWindows();
        var owners = ProcessOwners();
        var result = new List<ProcInfo>();
        var seen = new HashSet<int>();

        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                int pid;
                try { pid = p.Id; } catch { continue; }
                seen.Add(pid);

                string? path = null;
                long cpuTicks = 0, io = 0, read = 0, write = 0, ws = 0, peak = 0;
                int priority = 0;
                DateTime? start = null;

                var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (h != IntPtr.Zero)
                {
                    try
                    {
                        var sb = new StringBuilder(1024);
                        var size = sb.Capacity;
                        if (QueryFullProcessImageName(h, 0, sb, ref size)) path = sb.ToString();
                        if (GetProcessTimes(h, out var created, out _, out var kernel, out var user))
                        {
                            cpuTicks = kernel + user;
                            if (created > 0) start = DateTime.FromFileTime(created);
                        }
                        if (GetProcessIoCounters(h, out var counters))
                        {
                            read = (long)counters.ReadTransferCount;
                            write = (long)counters.WriteTransferCount;
                            io = read + write;
                        }
                        var mem = new PROCESS_MEMORY_COUNTERS { cb = (uint)Marshal.SizeOf<PROCESS_MEMORY_COUNTERS>() };
                        if (K32GetProcessMemoryInfo(h, ref mem, mem.cb))
                        {
                            ws = (long)mem.WorkingSetSize;
                            peak = (long)mem.PeakWorkingSetSize;
                        }
                        priority = (int)GetPriorityClass(h);
                    }
                    finally { CloseHandle(h); }
                }
                if (ws == 0) { try { ws = p.WorkingSet64; } catch { } }

                double cpu = 0, disk = 0;
                if (_prev.TryGetValue(pid, out var prev))
                {
                    var seconds = (now - prev.Ticks) / (double)Stopwatch.Frequency;
                    if (seconds > 0)
                    {
                        cpu = Math.Clamp((cpuTicks - prev.Cpu) / 1e7 / seconds / cores * 100, 0, 100);
                        disk = Math.Max(0, (io - prev.Io) / seconds);
                    }
                }
                _prev[pid] = (cpuTicks, io, now);

                int threads = 0, handles = 0, session = 0;
                string name;
                try { name = p.ProcessName; } catch { name = "?"; }
                try { threads = p.Threads.Count; } catch { }
                try { handles = p.HandleCount; } catch { }
                try { session = p.SessionId; } catch { }

                result.Add(new ProcInfo
                {
                    Pid = pid,
                    Name = pid == 0 ? "System Idle Process" : name,
                    Path = path,
                    Description = path is null ? null : Describe(path),
                    User = owners.TryGetValue(pid, out var u) ? u : "",
                    SessionId = session,
                    Cpu = pid == 0 ? 0 : cpu,
                    Memory = ws,
                    PeakMemory = peak,
                    Threads = threads,
                    Handles = handles,
                    PriorityClass = priority,
                    StartTime = start,
                    CpuTime = TimeSpan.FromTicks(cpuTicks),
                    IoRead = read,
                    IoWrite = write,
                    DiskRate = disk,
                    WindowTitle = windows.TryGetValue(pid, out var title) ? title : null,
                });
            }
        }

        foreach (var gone in _prev.Keys.Where(k => !seen.Contains(k)).ToList()) _prev.Remove(gone);
        return result;
    }

    private string? Describe(string path)
    {
        if (_descriptions.TryGetValue(path, out var d)) return d;
        try { d = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); } catch { d = null; }
        _descriptions[path] = string.IsNullOrWhiteSpace(d) ? null : d;
        return _descriptions[path];
    }

    /// <summary>Процессы с видимыми окнами верхнего уровня (то есть «приложения»).</summary>
    private static Dictionary<int, string> VisibleWindows()
    {
        var map = new Dictionary<int, string>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindow(hwnd, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
            var len = GetWindowTextLength(hwnd);
            if (len == 0) return true;
            var sb = new StringBuilder(len + 1);
            GetWindowText(hwnd, sb, sb.Capacity);
            GetWindowThreadProcessId(hwnd, out var pid);
            map.TryAdd((int)pid, sb.ToString());
            return true;
        }, IntPtr.Zero);
        return map;
    }

    /// <summary>Владельцы процессов (имя пользователя) через службы терминалов.</summary>
    private Dictionary<int, string> ProcessOwners()
    {
        var map = new Dictionary<int, string>();
        if (!WTSEnumerateProcesses(IntPtr.Zero, 0, 1, out var buffer, out var count)) return map;
        try
        {
            var size = Marshal.SizeOf<WTS_PROCESS_INFO>();
            for (var i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<WTS_PROCESS_INFO>(buffer + i * size);
                if (info.pUserSid == IntPtr.Zero) continue;
                try
                {
                    var sid = new SecurityIdentifier(info.pUserSid);
                    var key = sid.Value;
                    if (!_users.TryGetValue(key, out var name))
                    {
                        try { name = sid.Translate(typeof(NTAccount)).Value; } catch { name = key; }
                        var slash = name.IndexOf('\\');
                        if (slash >= 0) name = name[(slash + 1)..];
                        _users[key] = name;
                    }
                    map[info.ProcessId] = name;
                }
                catch { }
            }
        }
        finally { WTSFreeMemory(buffer); }
        return map;
    }

    // ---------------- Win32 ----------------

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr h);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool GetProcessTimes(IntPtr h, out long creation, out long exit, out long kernel, out long user);

    [DllImport("kernel32.dll")]
    private static extern bool GetProcessIoCounters(IntPtr h, out IO_COUNTERS counters);

    [DllImport("kernel32.dll")]
    private static extern uint GetPriorityClass(IntPtr h);

    [DllImport("kernel32.dll")]
    private static extern bool K32GetProcessMemoryInfo(IntPtr h, ref PROCESS_MEMORY_COUNTERS counters, uint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_MEMORY_COUNTERS
    {
        public uint cb;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
            QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [StructLayout(LayoutKind.Sequential)]
    private struct WTS_PROCESS_INFO
    {
        public int SessionId;
        public int ProcessId;
        public IntPtr pProcessName;
        public IntPtr pUserSid;
    }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSEnumerateProcesses(IntPtr server, int reserved, int version, out IntPtr info, out int count);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);
}

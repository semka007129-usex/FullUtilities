using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace FullUtilities.Services.SystemInfo;

/// <summary>
/// Приостановка процессов «до конца сеанса» (Диспетчер задач → Процессы). Процесс замораживается
/// (NtSuspendProcess) и его рабочий набор сбрасывается (EmptyWorkingSet) — память уходит в файл подкачки.
/// Замороженный процесс остаётся таким, пока его не возобновят или не перезагрузят ПК; список хранится
/// в suspended.json, чтобы после перезапуска программы его можно было возобновить.
/// </summary>
public static class SuspendedProcesses
{
    private sealed record Entry(int Pid, string Name, long StartTicks);

    /// <summary>Процессы, без которых не работают Windows, рабочий стол или сама программа, — их приостанавливать нельзя.</summary>
    public static readonly HashSet<string> Protected = new(SystemActions.CriticalProcesses, StringComparer.OrdinalIgnoreCase)
    {
        "svchost", "dwm", "explorer", "sihost", "ctfmon", "taskhostw", "conhost", "LogonUI", "audiodg",
        "spoolsv", "MsMpEng", "NisSrv", "SecurityHealthService", "TextInputHost", "ShellExperienceHost", "FullUtilities",
    };

    private static readonly string FilePath = Path.Combine(AppSettings.DataDir, "suspended.json");
    private static readonly object Sync = new();
    private static List<Entry>? _entries;

    public static bool IsSuspended(int pid)
    {
        lock (Sync) return Entries.Any(e => e.Pid == pid);
    }

    /// <summary>Приостанавливает процесс и освобождает его память. Возвращает текст ошибки или null; freed — освобождено байт.</summary>
    public static string? Suspend(int pid, out long freed)
    {
        freed = 0;
        try
        {
            using var p = Process.GetProcessById(pid);
            if (Protected.Contains(p.ProcessName)) return L.F("«{0}» нельзя приостановить: без него перестанет работать Windows", p.ProcessName);
            var before = p.WorkingSet64;
            var status = NtSuspendProcess(p.Handle);
            if (status != 0) return L.F("Не удалось приостановить {0} (код 0x{1:X8})", p.ProcessName, status);
            EmptyWorkingSet(p.Handle);
            p.Refresh();
            freed = Math.Max(0, before - p.WorkingSet64);
            lock (Sync)
            {
                Entries.RemoveAll(e => e.Pid == pid);
                Entries.Add(new Entry(pid, p.ProcessName, p.StartTime.Ticks));
                Save();
            }
            AppLog.Info("proc.suspend", L.F("Приостановлен процесс {0} (PID {1}), освобождено {2}", p.ProcessName, pid, Format.Size(freed)));
            return null;
        }
        catch (ArgumentException) { return null; } // процесс уже завершился
        catch (Exception ex) { return ex.Message; }
    }

    public static string? Resume(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            var status = NtResumeProcess(p.Handle);
            if (status != 0) return L.F("Не удалось возобновить {0} (код 0x{1:X8})", p.ProcessName, status);
            AppLog.Info("proc.resume", L.F("Возобновлён процесс {0} (PID {1})", p.ProcessName, pid));
            return null;
        }
        catch (ArgumentException) { return null; }
        catch (Exception ex) { return ex.Message; }
        finally
        {
            lock (Sync) { Entries.RemoveAll(e => e.Pid == pid); Save(); }
        }
    }

    /// <summary>Записи из файла, процессы которых ещё живы (тот же PID и то же время запуска).</summary>
    private static List<Entry> Entries
    {
        get
        {
            if (_entries is not null) return _entries;
            _entries = [];
            try
            {
                if (File.Exists(FilePath))
                    foreach (var e in JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(FilePath)) ?? [])
                        if (IsAlive(e)) _entries.Add(e);
            }
            catch { }
            return _entries;
        }
    }

    private static bool IsAlive(Entry e)
    {
        try
        {
            using var p = Process.GetProcessById(e.Pid);
            return p.StartTime.Ticks == e.StartTicks;
        }
        catch { return false; }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(_entries ?? []));
        }
        catch { }
    }

    [DllImport("ntdll.dll")] private static extern int NtSuspendProcess(IntPtr process);
    [DllImport("ntdll.dll")] private static extern int NtResumeProcess(IntPtr process);
    [DllImport("psapi.dll")] private static extern bool EmptyWorkingSet(IntPtr process);
}

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using FullUtilities.Core;
using FullUtilities.Services.Security;

namespace FullUtilities.Services.SystemInfo;

public sealed record SessionInfo(int Id, string User, string Domain, string State, DateTime? LogonTime);

public sealed class ServiceInfo : ObservableObject, UI.ISearchable
{
    private bool _isMatch;
    public required string Name { get; init; }
    public required string DisplayName { get; init; }
    public string Description { get; init; } = "";
    public string State { get; init; } = "";
    public string StartMode { get; init; } = "";
    public int ProcessId { get; init; }

    public string StateText => State switch
    {
        "Running" => L.T("Выполняется"),
        "Stopped" => L.T("Остановлена"),
        "Paused" => L.T("Приостановлена"),
        "Start Pending" => L.T("Запускается"),
        "Stop Pending" => L.T("Останавливается"),
        _ => State,
    };

    public string StateBrushKey => State == "Running" ? "B.Success" : "B.TextMuted";

    public string StartModeText => StartMode switch
    {
        "Auto" => L.T("Автоматически"),
        "Manual" => L.T("Вручную"),
        "Disabled" => L.T("Отключена"),
        "Boot" or "System" => L.T("Системная"),
        _ => StartMode,
    };

    public string PidText => ProcessId > 0 ? ProcessId.ToString() : "";
    public string SearchText => $"{Name} {DisplayName} {Description}";
    public bool IsMatch { get => _isMatch; set => Set(ref _isMatch, value); }
}

/// <summary>Действия Диспетчера задач: процессы, сеансы пользователей, службы.</summary>
public static class SystemActions
{
    /// <summary>Процессы, без которых Windows не работает, — их завершение запрещено.</summary>
    public static readonly HashSet<string> CriticalProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "System Idle Process", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon",
        "services", "lsass", "Memory Compression", "MemCompression", "fontdrvhost", "LsaIso", "Secure System",
    };

    public static string? Kill(int pid, bool tree)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (CriticalProcesses.Contains(p.ProcessName)) return L.F("«{0}» — системный процесс Windows, его завершение приведёт к сбою системы", p.ProcessName);
            var name = p.ProcessName;
            p.Kill(entireProcessTree: tree);
            AppLog.Info("proc.kill", L.F("Завершён процесс {0} (PID {1}){2}", name, pid, (tree ? L.T(" с дочерними процессами") : "")));
            return null;
        }
        catch (ArgumentException) { return null; } // процесс уже завершился
        catch (Exception ex) { return ex.Message; }
    }

    public static string? SetPriority(int pid, ProcessPriorityClass priority)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.PriorityClass = priority;
            AppLog.Info("proc.priority", L.F("Приоритет {0} (PID {1}): {2}", p.ProcessName, pid, priority));
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    public static string PriorityName(int priorityClass) => priorityClass switch
    {
        0x100 => L.T("Реального времени"),
        0x80 => L.T("Высокий"),
        0x8000 => L.T("Выше среднего"),
        0x20 => L.T("Обычный"),
        0x4000 => L.T("Ниже среднего"),
        0x40 => L.T("Низкий"),
        _ => "—",
    };

    // ---------------- Пользователи ----------------

    public static List<SessionInfo> Sessions()
    {
        var list = new List<SessionInfo>();
        if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out var buffer, out var count)) return list;
        try
        {
            var size = Marshal.SizeOf<WTS_SESSION_INFO>();
            for (var i = 0; i < count; i++)
            {
                var s = Marshal.PtrToStructure<WTS_SESSION_INFO>(buffer + i * size);
                var user = Query(s.SessionId, 5);   // WTSUserName
                if (string.IsNullOrEmpty(user)) continue;
                var domain = Query(s.SessionId, 7); // WTSDomainName
                DateTime? logon = null;
                if (WTSQuerySessionInformation(IntPtr.Zero, s.SessionId, 24 /* WTSSessionInfo */, out var info, out var bytes) && bytes >= 216)
                {
                    try
                    {
                        var ft = Marshal.ReadInt64(info, 200); // WTSINFO.LogonTime
                        if (ft > 0) logon = DateTime.FromFileTime(ft);
                    }
                    finally { WTSFreeMemory(info); }
                }
                var state = s.State switch
                {
                    0 => L.T("Активен"),
                    1 => L.T("Подключён"),
                    4 => L.T("Отключён"),
                    _ => L.T("Неактивен"),
                };
                list.Add(new SessionInfo(s.SessionId, user, domain, state, logon));
            }
        }
        finally { WTSFreeMemory(buffer); }
        return list;
    }

    private static string Query(int session, int infoClass)
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, session, infoClass, out var ptr, out _)) return "";
        try { return Marshal.PtrToStringUni(ptr) ?? ""; }
        finally { WTSFreeMemory(ptr); }
    }

    // ---------------- Службы ----------------

    public static async Task<List<ServiceInfo>> ServicesAsync()
    {
        const string script = """
            $list = @(Get-CimInstance Win32_Service | Select-Object Name, DisplayName, Description, State, StartMode, ProcessId)
            ConvertTo-Json -InputObject $list -Compress
            """;
        var json = await PowerShellRunner.RunJsonAsync(script, TimeSpan.FromSeconds(60));
        return json.AsArray().Select(e => new ServiceInfo
        {
            Name = e.Str("Name") ?? "",
            DisplayName = e.Str("DisplayName") ?? e.Str("Name") ?? "",
            Description = e.Str("Description") ?? "",
            State = e.Str("State") ?? "",
            StartMode = e.Str("StartMode") ?? "",
            ProcessId = e.Int("ProcessId"),
        }).Where(s => s.Name.Length > 0).OrderBy(s => s.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Запуск, остановка или смена типа запуска службы через sc.exe. Возвращает текст ошибки или null.</summary>
    public static async Task<string?> ServiceCommandAsync(string name, string action)
    {
        string[] args = action switch
        {
            "start" => ["start", name],
            "stop" => ["stop", name],
            "auto" => ["config", name, "start=", "auto"],
            "manual" => ["config", name, "start=", "demand"],
            "disabled" => ["config", name, "start=", "disabled"],
            _ => throw new ArgumentException(action),
        };
        var r = await ProcessRunner.CaptureAsync("sc.exe", args, TimeSpan.FromSeconds(30));
        AppLog.Info("service." + action, L.F("Служба {0}: {1} (код {2})", name, action, r?.ExitCode));
        if (r is null) return L.T("Не удалось выполнить команду");
        // 1056 — служба уже запущена, 1062 — уже остановлена: это не ошибка
        if (r.ExitCode is 0 or 1056 or 1062) return null;
        var text = (r.Output + " " + r.Error).Trim();
        return string.IsNullOrEmpty(text) ? L.F("Код ошибки {0}", r.ExitCode) : text.Split('\n').Last(l => l.Trim().Length > 0).Trim();
    }

    /// <summary>Ждёт, пока служба перейдёт в нужное состояние (для перезапуска).</summary>
    public static async Task WaitServiceStateAsync(string name, string state, TimeSpan timeout)
    {
        var until = DateTime.Now + timeout;
        while (DateTime.Now < until)
        {
            var r = await ProcessRunner.CaptureAsync("sc.exe", ["query", name], TimeSpan.FromSeconds(10));
            if (r?.Output.Contains(state, StringComparison.OrdinalIgnoreCase) == true) return;
            await Task.Delay(500);
        }
    }

    // ---------------- Win32 ----------------

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WTS_SESSION_INFO
    {
        public int SessionId;
        public IntPtr pWinStationName;
        public int State;
    }

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "WTSEnumerateSessionsW")]
    private static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr info, out int count);

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "WTSQuerySessionInformationW")]
    private static extern bool WTSQuerySessionInformation(IntPtr server, int session, int infoClass, out IntPtr buffer, out int bytes);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);
}

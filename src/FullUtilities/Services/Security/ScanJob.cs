using System.Diagnostics;
using System.IO;
using System.Text.Json;
using FullUtilities.Core;

namespace FullUtilities.Services.Security;

public sealed class ScanLogLine
{
    public LogKind Kind { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>Состояние фоновой проверки (scan\status.json), общее для окна программы и процесса проверки.</summary>
public sealed class ScanStatus
{
    public string State { get; set; } = "running"; // running | done | cancelled | failed
    public ScanKind Kind { get; set; }
    public string? Path { get; set; }
    public string Origin { get; set; } = "user"; // user | background
    public DateTime Started { get; set; } = DateTime.Now;
    public DateTime? Finished { get; set; }
    public string Current { get; set; } = "";
    public int Done { get; set; }
    public int Total { get; set; }
    public List<ScanLogLine> Log { get; set; } = [];
    public string? Summary { get; set; }
    public int ActiveThreats { get; set; }
    public ThreatSeverity Level { get; set; }
    public bool Success { get; set; }
    public int Pid { get; set; }

    public string Title => Kind switch
    {
        ScanKind.Quick => Origin == "background" ? L.T("Фоновая проверка") : L.T("Быстрая проверка"),
        ScanKind.Full => L.T("Полная проверка"),
        _ => L.T("Выборочная проверка"),
    };
}

/// <summary>
/// Фоновая проверка выполняется отдельным процессом (FullUtilities.exe --scan), поэтому она
/// продолжается после закрытия окна программы. Обмен данными — через файлы в папке scan.
/// </summary>
public static class ScanJob
{
    public static string Dir { get; } = System.IO.Path.Combine(AppSettings.DataDir, "scan");
    private static string StatusPath => System.IO.Path.Combine(Dir, "status.json");
    private static string CancelPath => System.IO.Path.Combine(Dir, "cancel");
    private static string ViewerPath => System.IO.Path.Combine(Dir, "viewer");

    /// <summary>Запускает проверку в отдельном процессе. false — проверка уже идёт.</summary>
    public static bool Start(ScanKind kind, string? path, string origin = "user")
    {
        if (IsRunning(out _)) return false;
        Directory.CreateDirectory(Dir);
        TryDelete(CancelPath);
        var status = new ScanStatus { Kind = kind, Path = path, Origin = origin, Current = L.T("Запуск…") };
        Save(status);

        var p = Process.Start(new ProcessStartInfo(SelfManager.ExePath, $"--scan \"{Dir}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
        if (p is null) return false;
        status.Pid = p.Id;
        Save(status);
        return true;
    }

    public static ScanStatus? Read()
    {
        for (var i = 0; i < 3; i++)
        {
            try
            {
                if (!File.Exists(StatusPath)) return null;
                return JsonSerializer.Deserialize<ScanStatus>(File.ReadAllText(StatusPath));
            }
            catch (IOException) { Thread.Sleep(30); }
            catch (JsonException) { Thread.Sleep(30); }
        }
        return null;
    }

    public static bool IsRunning(out ScanStatus? status)
    {
        status = Read();
        if (status is not { State: "running" }) return false;
        if (status.Pid == 0) return DateTime.Now - status.Started < TimeSpan.FromSeconds(15);
        try { return !Process.GetProcessById(status.Pid).HasExited; }
        catch { return false; }
    }

    public static void Save(ScanStatus status)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = StatusPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(status));
            File.Move(tmp, StatusPath, overwrite: true);
        }
        catch { }
    }

    public static void RequestCancel()
    {
        try { File.WriteAllText(CancelPath, "1"); } catch { }
    }

    public static bool CancelRequested => File.Exists(CancelPath);

    /// <summary>Окно программы сообщает, что следит за проверкой (тогда уведомление не нужно).</summary>
    public static void Heartbeat()
    {
        try { File.WriteAllText(ViewerPath, DateTime.Now.ToString("O")); } catch { }
    }

    public static bool ViewerActive =>
        File.Exists(ViewerPath) && DateTime.Now - File.GetLastWriteTime(ViewerPath) < TimeSpan.FromSeconds(4);

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}

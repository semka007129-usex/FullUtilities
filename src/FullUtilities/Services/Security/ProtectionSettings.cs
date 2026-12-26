using System.IO;
using System.Text.Json;

namespace FullUtilities.Services.Security;

/// <summary>Настройки активной защиты (%LocalAppData%\FullUtilities\protection.json).</summary>
public sealed class ProtectionSettings
{
    /// <summary>Проверка загрузок браузера: каждый новый файл в «Загрузках» сразу проверяется.</summary>
    public bool DownloadsGuard { get; set; }

    /// <summary>Фоновая проверка компьютера раз в <see cref="BackgroundScanHours"/> часов.</summary>
    public bool BackgroundScan { get; set; }
    public int BackgroundScanHours { get; set; } = 6;

    /// <summary>Контроль автозагрузки: оповещение о новых программах в автозапуске.</summary>
    public bool AutorunGuard { get; set; }

    /// <summary>Проверка флешек и внешних дисков при подключении.</summary>
    public bool UsbGuard { get; set; }

    /// <summary>Слежение за угрозами, которые обнаружил Защитник Windows в реальном времени.</summary>
    public bool ThreatAlerts { get; set; }

    /// <summary>Уведомления FullUtilities на ПК.</summary>
    public bool Notifications { get; set; } = true;

    public bool AnyFeature => DownloadsGuard || BackgroundScan || AutorunGuard || UsbGuard || ThreatAlerts;

    public int EnabledCount => new[] { DownloadsGuard, BackgroundScan, AutorunGuard, UsbGuard, ThreatAlerts }.Count(x => x);

    public static string FilePath => Path.Combine(AppSettings.DataDir, "protection.json");

    public static ProtectionSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<ProtectionSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(AppSettings.DataDir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

/// <summary>Служебное состояние агента (agent-state.json).</summary>
public sealed class AgentState
{
    public DateTime? LastBackgroundScan { get; set; }

    private static string FilePath => Path.Combine(AppSettings.DataDir, "agent-state.json");

    public static AgentState Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<AgentState>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { }
        return new();
    }

    public void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(this)); } catch { }
    }
}

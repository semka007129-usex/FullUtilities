using FullUtilities.Core;
using Microsoft.Win32;

namespace FullUtilities.Services.Security;

public enum ThreatSeverity { None = 0, Low = 1, Medium = 2, High = 3, Critical = 4 }

public enum ThreatOrigin { Defender, Autorun }

/// <summary>Обнаруженная угроза (из журнала Защитника Windows или проверки автозагрузки).</summary>
public sealed class ThreatItem : ObservableObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string TypeName { get; init; }
    public ThreatSeverity Severity { get; init; }
    public ThreatOrigin Origin { get; init; }

    /// <summary>Файл угрозы (может уже не существовать, если Защитник его обезвредил).</summary>
    public string? FilePath { get; init; }

    /// <summary>Откуда исходит угроза: процесс, браузер, автозагрузка…</summary>
    public string Source { get; init; } = "—";
    public DateTime? DetectedAt { get; init; }

    /// <summary>true — угроза не обезврежена и требует действия.</summary>
    public bool IsActive { get; init; }
    public string StatusText { get; init; } = "";

    // Для угроз из автозагрузки — где находится запись реестра
    public RegistryHive RegHive { get; init; }
    public RegistryView RegView { get; init; }
    public string? RegKey { get; init; }
    public string? RegValue { get; init; }

    public string Folder => System.IO.Path.GetDirectoryName(FilePath ?? "") ?? "—";
    public string Location => FilePath ?? (RegKey is null ? "—" : Cleaner.RegistryDisplay(RegHive, RegView, RegKey) + " → " + RegValue);
    public string SeverityText => SeverityName(Severity);
    public string DateText => DetectedAt?.ToString("dd.MM.yyyy HH:mm") ?? "—";
    public string BrushKey => IsActive ? SeverityBrushKey(Severity) : "B.TextMuted";
    public string Details => L.F("{0}  ·  уровень: {1}  ·  {2}", TypeName, SeverityText.ToLowerInvariant(), StatusText);

    public static string SeverityName(ThreatSeverity s) => s switch
    {
        ThreatSeverity.Critical => L.T("Критический"),
        ThreatSeverity.High => L.T("Высокий"),
        ThreatSeverity.Medium => L.T("Средний"),
        ThreatSeverity.Low => L.T("Низкий"),
        _ => L.T("Нет угроз"),
    };

    public static string SeverityBrushKey(ThreatSeverity s) => s switch
    {
        ThreatSeverity.Critical or ThreatSeverity.High => "B.Danger",
        ThreatSeverity.Medium => "B.MatchBorder",
        ThreatSeverity.Low => "B.MatchBorder",
        _ => "B.Success",
    };
}

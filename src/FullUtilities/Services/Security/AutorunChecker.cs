using System.IO;
using FullUtilities.Modules.Apps;
using Microsoft.Win32;

namespace FullUtilities.Services.Security;

/// <summary>
/// Дополнительная проверка автозагрузки в реестре (входит в полную проверку):
/// записи, запускающие программы из временных папок, и записи на несуществующие файлы.
/// </summary>
public static class AutorunChecker
{
    private static readonly (RegistryHive Hive, RegistryView View, string Key)[] RunKeys =
    [
        (RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Run"),
        (RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\RunOnce"),
        (RegistryHive.LocalMachine, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Run"),
        (RegistryHive.LocalMachine, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\RunOnce"),
        (RegistryHive.LocalMachine, RegistryView.Registry32, @"Software\Microsoft\Windows\CurrentVersion\Run"),
        (RegistryHive.LocalMachine, RegistryView.Registry32, @"Software\Microsoft\Windows\CurrentVersion\RunOnce"),
    ];

    public static List<ThreatItem> Check()
    {
        var result = new List<ThreatItem>();
        var temp = PathSafety.Normalize(Path.GetTempPath());
        var winTemp = PathSafety.Normalize(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"));

        foreach (var (hive, view, keyPath) in RunKeys)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(keyPath);
                if (key is null) continue;
                foreach (var valueName in key.GetValueNames())
                {
                    if (key.GetValue(valueName) is not string command || string.IsNullOrWhiteSpace(command)) continue;
                    var (file, _) = UninstallerLauncher.Split(command);
                    if (file is null || !Path.IsPathRooted(file)) continue;

                    string full;
                    try { full = PathSafety.Normalize(file); } catch { continue; }
                    var display = string.IsNullOrEmpty(valueName) ? L.T("(по умолчанию)") : valueName;

                    if (PathSafety.IsSameOrInside(full, temp) || PathSafety.IsSameOrInside(full, winTemp))
                    {
                        result.Add(Make(hive, view, keyPath, valueName, full, ThreatSeverity.Medium,
                            L.F("Автозапуск из временной папки: {0}", display), L.T("Подозрительный автозапуск"), File.Exists(full)));
                    }
                    else if (!File.Exists(full))
                    {
                        result.Add(Make(hive, view, keyPath, valueName, full, ThreatSeverity.Low,
                            L.F("Нерабочая запись автозапуска: {0}", display), L.T("Остаток в автозагрузке"), false));
                    }
                }
            }
            catch { }
        }
        return result;
    }

    private static ThreatItem Make(RegistryHive hive, RegistryView view, string key, string value, string file,
        ThreatSeverity severity, string name, string type, bool fileExists) => new()
    {
        Id = $"run:{hive}:{view}:{key}:{value}",
        Name = name,
        TypeName = type,
        Severity = severity,
        Origin = ThreatOrigin.Autorun,
        FilePath = file,
        Source = L.T("Автозагрузка (реестр)"),
        DetectedAt = DateTime.Now,
        IsActive = true,
        StatusText = fileExists ? L.T("Требует действия") : L.T("Файл отсутствует"),
        RegHive = hive,
        RegView = view,
        RegKey = key,
        RegValue = value,
    };

    public static bool RemoveEntry(ThreatItem t)
    {
        if (t.RegKey is null || t.RegValue is null) return false;
        try
        {
            using var root = RegistryKey.OpenBaseKey(t.RegHive, t.RegView);
            using var key = root.OpenSubKey(t.RegKey, writable: true);
            key?.DeleteValue(t.RegValue, throwOnMissingValue: false);
            return true;
        }
        catch { return false; }
    }
}

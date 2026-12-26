using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace FullUtilities.Services;

/// <summary>Запись о программе из раздела реестра «...\CurrentVersion\Uninstall».</summary>
public sealed class UninstallEntry
{
    public required RegistryHive Hive { get; init; }
    public required RegistryView View { get; init; }
    public required string SubKeyPath { get; init; }
    public required string KeyName { get; init; }

    public string DisplayName { get; init; } = "";
    public string? DisplayVersion { get; init; }
    public string? Publisher { get; init; }
    public string? InstallLocation { get; init; }
    public string? DisplayIcon { get; init; }
    public string? UninstallString { get; init; }
    public string? QuietUninstallString { get; init; }
    public long? EstimatedSizeBytes { get; init; }
    public DateTime? InstallDate { get; init; }
    public bool IsSystemComponent { get; init; }
    public bool IsWindowsInstaller { get; init; }
    public string? ParentKeyName { get; init; }
    public string? ReleaseType { get; init; }

    public bool IsMsiProduct => IsWindowsInstaller || (Guid.TryParse(KeyName, out _) &&
        (UninstallString?.Contains("msiexec", StringComparison.OrdinalIgnoreCase) ?? false));

    public string DisplayKey => Cleaner.RegistryDisplay(Hive, View, SubKeyPath);

    /// <summary>Папка установки: InstallLocation или папка из DisplayIcon.</summary>
    public string? ResolveInstallDir()
    {
        if (TryDir(InstallLocation) is { } d) return d;
        if (!string.IsNullOrWhiteSpace(DisplayIcon))
        {
            var (file, _) = IconExtractor.ParseIconPath(DisplayIcon);
            var dir = SafeDirName(file);
            if (dir is not null && !dir.Contains(@"\Installer", StringComparison.OrdinalIgnoreCase) && TryDir(dir) is { } d2) return d2;
        }
        return null;
    }

    private static string? SafeDirName(string? file)
    {
        try { return string.IsNullOrWhiteSpace(file) ? null : Path.GetDirectoryName(file); } catch { return null; }
    }

    private static string? TryDir(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var full = PathSafety.Normalize(path);
            return Directory.Exists(full) ? full : null;
        }
        catch { return null; }
    }

    public bool StillExists()
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(Hive, View);
            using var k = root.OpenSubKey(SubKeyPath);
            return k is not null;
        }
        catch { return false; }
    }
}

public static class UninstallRegistry
{
    public const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly Regex KbUpdate = new(@"\(KB\d{6,}\)|^Update for|^Security Update for|^Hotfix for", RegexOptions.IgnoreCase);

    /// <summary>Читает все записи об установленных программах (64/32 бит, все пользователи и текущий).</summary>
    public static List<UninstallEntry> ReadAll()
    {
        var list = new List<UninstallEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sources = new (RegistryHive, RegistryView)[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Registry64),
            (RegistryHive.CurrentUser, RegistryView.Registry32),
        };

        foreach (var (hive, view) in sources)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = root.OpenSubKey(UninstallPath);
                if (uninstall is null) continue;
                foreach (var name in uninstall.GetSubKeyNames())
                {
                    try
                    {
                        using var key = uninstall.OpenSubKey(name);
                        if (key is null) continue;
                        var entry = Read(key, hive, view, name);
                        if (entry is null) continue;
                        // HKCU 32/64 обычно указывают на один и тот же ключ — убираем дубликаты.
                        var id = $"{hive}|{name}|{entry.DisplayName}|{entry.DisplayVersion}|{(hive == RegistryHive.LocalMachine ? view : 0)}";
                        if (seen.Add(id)) list.Add(entry);
                    }
                    catch { /* повреждённый ключ */ }
                }
            }
            catch { /* нет доступа */ }
        }
        return list;
    }

    /// <summary>Только «обычные» программы, которые показывает Панель управления.</summary>
    public static bool IsUserVisibleApp(UninstallEntry e) =>
        !string.IsNullOrWhiteSpace(e.DisplayName)
        && !e.IsSystemComponent
        && !string.IsNullOrWhiteSpace(e.UninstallString ?? e.QuietUninstallString)
        && string.IsNullOrEmpty(e.ParentKeyName)
        && e.ReleaseType is not ("Update" or "Hotfix" or "Security Update" or "ServicePack")
        && !KbUpdate.IsMatch(e.DisplayName);

    private static UninstallEntry? Read(RegistryKey key, RegistryHive hive, RegistryView view, string name)
    {
        var displayName = (key.GetValue("DisplayName") as string)?.Trim();
        if (string.IsNullOrEmpty(displayName)) return null;

        long? size = key.GetValue("EstimatedSize") switch
        {
            int kb when kb > 0 => kb * 1024L,
            long kb when kb > 0 => kb * 1024L,
            _ => null,
        };

        DateTime? date = null;
        if (key.GetValue("InstallDate") is string d && DateTime.TryParseExact(d.Trim(), "yyyyMMdd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            date = parsed;
        date ??= GetLastWriteTime(key);

        return new UninstallEntry
        {
            Hive = hive,
            View = view,
            KeyName = name,
            SubKeyPath = UninstallPath + "\\" + name,
            DisplayName = displayName,
            DisplayVersion = (key.GetValue("DisplayVersion") as string)?.Trim(),
            Publisher = (key.GetValue("Publisher") as string)?.Trim(),
            InstallLocation = (key.GetValue("InstallLocation") as string)?.Trim().Trim('"'),
            DisplayIcon = (key.GetValue("DisplayIcon") as string)?.Trim(),
            UninstallString = (key.GetValue("UninstallString") as string)?.Trim(),
            QuietUninstallString = (key.GetValue("QuietUninstallString") as string)?.Trim(),
            EstimatedSizeBytes = size,
            InstallDate = date,
            IsSystemComponent = key.GetValue("SystemComponent") is int sc && sc == 1,
            IsWindowsInstaller = key.GetValue("WindowsInstaller") is int wi && wi == 1,
            ParentKeyName = key.GetValue("ParentKeyName") as string,
            ReleaseType = key.GetValue("ReleaseType") as string,
        };
    }

    private static DateTime? GetLastWriteTime(RegistryKey key)
    {
        try
        {
            if (Native.RegQueryInfoKey(key.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out var ft) == 0 && ft > 0)
                return DateTime.FromFileTime(ft);
        }
        catch { }
        return null;
    }
}

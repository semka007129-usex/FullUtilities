using System.IO;

namespace FullUtilities.Services;

/// <summary>
/// Защита от удаления системных и общих папок. Любое удаление папки в программе
/// обязано проходить через <see cref="IsProtected"/>.
/// </summary>
public static class PathSafety
{
    private static readonly Lazy<HashSet<string>> ProtectedRoots = new(BuildRoots);

    /// <summary>Имена, которые никогда не считаются «папкой программы» при поиске остатков.</summary>
    public static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Windows", "Common Files", "Packages", "Programs", "Temp", "Tmp", "Users", "User", "Default",
        "Public", "Installer", "Package Cache", "System", "System32", "Drivers", "Fonts", "Classes", "Policies",
        "Wow6432Node", "Clients", "RegisteredApplications", "Intel", "NVIDIA", "NVIDIA Corporation", "AMD",
        "Apple", "Google", "Mozilla", "Adobe", "Oracle", "Java", "Python", "dotnet", "Microsoft.NET",
        "WindowsApps", "Application Data", "Local", "Roaming", "LocalLow", "Desktop", "Documents", "Downloads",
        "Start Menu", "Startup", "Cache", "Caches", "Logs", "Log", "Data", "Settings", "Config", "Update",
        "Updater", "Uninstall", "Setup", "Tools", "Bin", "Lib", "Shared", "Common", "Software", "Inc", "LLC",
        "Corporation", "Studio", "App", "Apps", "Game", "Games", "Launcher", "Client", "Service", "Services",
        "Runtime", "Redistributable", "Driver", "Plugin", "Plugins", "Extensions", "Help", "Docs", "Files",
        "FullUtilities",
    };

    private static HashSet<string> BuildRoots()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            try { set.Add(Normalize(p)); } catch { /* игнорируем некорректные пути */ }
        }

        foreach (Environment.SpecialFolder f in Enum.GetValues<Environment.SpecialFolder>())
            Add(Environment.GetFolderPath(f));

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        Add(Path.Combine(local, "Programs"));
        Add(Path.Combine(local, "Temp"));
        Add(Path.Combine(local, "Packages"));
        Add(Path.Combine(local, "Microsoft"));
        Add(Path.Combine(profile, "AppData"));
        Add(Path.Combine(profile, "AppData", "LocalLow"));
        Add(Path.Combine(profile, "Downloads"));
        Add(Path.Combine(profile, ".nuget"));
        Add(Path.Combine(progData, "Package Cache"));
        Add(Path.Combine(progData, "Microsoft"));
        Add(Path.Combine(local, "Package Cache"));
        Add(Path.GetTempPath());
        Add(Environment.GetEnvironmentVariable("ProgramW6432"));
        Add(Environment.GetEnvironmentVariable("CommonProgramW6432"));
        Add(Path.GetDirectoryName(profile)); // C:\Users
        Add(AppContext.BaseDirectory);
        return set;
    }

    public static string Normalize(string path) =>
        Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')))
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    /// <summary>true — путь нельзя удалять ни при каких условиях.</summary>
    public static bool IsProtected(string path)
    {
        string full;
        try { full = Normalize(path); }
        catch { return true; }

        if (full.Length < 4) return true;                          // «C:» / «C:\»
        if (Path.GetPathRoot(full)?.TrimEnd('\\').Equals(full, StringComparison.OrdinalIgnoreCase) == true) return true;

        var windows = Normalize(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        if (IsSameOrInside(full, windows)) return true;              // всё внутри C:\Windows

        foreach (var root in ProtectedRoots.Value)
        {
            if (full.Equals(root, StringComparison.OrdinalIgnoreCase)) return true;
            if (IsSameOrInside(root, full)) return true;             // путь — предок защищённой папки
        }

        // Сама программа FullUtilities и её исходники
        var self = Normalize(AppContext.BaseDirectory);
        if (IsSameOrInside(self, full) || IsSameOrInside(full, self)) return true;

        return false;
    }

    /// <summary>true, если <paramref name="path"/> совпадает с <paramref name="parent"/> или лежит внутри неё.</summary>
    public static bool IsSameOrInside(string path, string parent)
    {
        if (path.Equals(parent, StringComparison.OrdinalIgnoreCase)) return true;
        return path.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}

using System.IO;
using System.Text.RegularExpressions;
using FullUtilities.Core;
using FullUtilities.Services;
using Microsoft.Win32;

namespace FullUtilities.Modules.Apps;

public enum LeftoverKind { Folder, Shortcut, Registry }

public sealed record Leftover(LeftoverKind Kind, string Display, string? Path = null,
    RegistryHive Hive = default, RegistryView View = default, string? SubKey = null)
{
    public string Glyph => Kind switch
    {
        LeftoverKind.Folder => "\uE8B7",
        LeftoverKind.Shortcut => "\uE71B",
        _ => "\uE713",
    };
}

/// <summary>
/// Поиск остатков программы после работы её деинсталлятора: папка установки, данные в
/// AppData/ProgramData, ярлыки, ключи реестра, кэш установщика. Папки, которые используются
/// другими установленными программами или являются системными, никогда не попадают в список.
/// </summary>
public static class LeftoverScanner
{
    private static readonly Regex TrailingParens = new(@"\s*\([^)]*\)\s*$");
    private static readonly Regex TrailingVersion = new(@"[\s\-_,]*(v|version\s*)?\d+([\.\-]\d+)+[\w\.\-]*\s*$|[\s\-_]+(x64|x86|amd64|arm64|64-bit|32-bit)\s*$", RegexOptions.IgnoreCase);
    private static readonly Regex CompanySuffix = new(@"[,\s]+(Inc\.?|LLC|L\.L\.C\.|Ltd\.?|Limited|Corp\.?|Corporation|GmbH|S\.A\.|SA|s\.r\.o\.|Co\.|AG|B\.V\.|BV|Pty|Technologies|Software|Group|Foundation)\s*$", RegexOptions.IgnoreCase);

    /// <summary>Название без версии и разрядности: «7-Zip 23.01 (x64)» → «7-Zip».</summary>
    public static string CleanName(string name)
    {
        var s = name.Trim();
        string prev;
        do
        {
            prev = s;
            s = TrailingParens.Replace(s, "");
            s = TrailingVersion.Replace(s, "");
            s = s.Trim(' ', '-', '_', ',', '.');
        } while (s != prev && s.Length > 0);
        return s.Length > 0 ? s : name.Trim();
    }

    public static string? CleanPublisher(string? publisher)
    {
        if (string.IsNullOrWhiteSpace(publisher)) return null;
        var s = publisher.Trim();
        string prev;
        do { prev = s; s = CompanySuffix.Replace(s, "").Trim(' ', ',', '.'); } while (s != prev);
        return s.Length > 0 ? s : null;
    }

    /// <summary>Папка программы, определяется ДО запуска деинсталлятора.</summary>
    public static string? GuessInstallDir(UninstallEntry e)
    {
        var dir = e.ResolveInstallDir();
        if (dir is not null) return PathSafety.IsProtected(dir) ? null : dir;

        // Папка, где лежит деинсталлятор (например C:\Program Files\App\unins000.exe)
        var (file, _) = UninstallerLauncher.Split(e.UninstallString ?? "");
        if (file is null || !System.IO.Path.IsPathRooted(file)) return null;
        try
        {
            var d = System.IO.Path.GetDirectoryName(PathSafety.Normalize(file));
            if (d is null || !Directory.Exists(d) || PathSafety.IsProtected(d)) return null;
            if (d.Contains(@"\Package Cache\", StringComparison.OrdinalIgnoreCase) ||
                d.Contains(@"\Temp", StringComparison.OrdinalIgnoreCase) ||
                d.Contains(@"\Installer", StringComparison.OrdinalIgnoreCase)) return null;
            return d;
        }
        catch { return null; }
    }

    public static List<Leftover> Scan(UninstallEntry target, string? installDir)
    {
        var result = new List<Leftover>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Программы, которые остались в системе после работы деинсталлятора
        var others = UninstallRegistry.ReadAll()
            .Where(o => !(o.Hive == target.Hive && o.View == target.View && o.KeyName.Equals(target.KeyName, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var otherDirs = others.Select(o => o.ResolveInstallDir()).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var otherNames = new HashSet<string>(others.Select(o => CleanName(o.DisplayName)), StringComparer.OrdinalIgnoreCase);

        var name = CleanName(target.DisplayName);
        var publisher = CleanPublisher(target.Publisher);
        var names = new List<string> { name };
        if (publisher is not null && name.StartsWith(publisher + " ", StringComparison.OrdinalIgnoreCase))
            names.Add(name[(publisher.Length + 1)..].Trim());
        names = names.Where(IsUsableName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var nameConflict = otherNames.Contains(name);

        bool UsedByOthers(string dir) => otherDirs.Any(o => PathSafety.IsSameOrInside(dir, o) || PathSafety.IsSameOrInside(o, dir));

        void AddFolder(string path)
        {
            try
            {
                var full = PathSafety.Normalize(path);
                if (!Directory.Exists(full) || PathSafety.IsProtected(full) || UsedByOthers(full)) return;
                if (result.Any(r => r.Kind == LeftoverKind.Folder && r.Path is not null && PathSafety.IsSameOrInside(full, r.Path))) return;
                if (!seenPaths.Add(full)) return;
                result.RemoveAll(r => r.Kind == LeftoverKind.Folder && r.Path is not null && PathSafety.IsSameOrInside(r.Path, full));
                var size = Cleaner.DirectorySize(full);
                result.Add(new Leftover(LeftoverKind.Folder, $"{full}  ({Format.Size(size)})", full));
            }
            catch { }
        }

        // 1. Папка установки
        if (installDir is not null) AddFolder(installDir);

        // 2. Данные программы в стандартных местах (только по точному совпадению имени)
        if (!nameConflict)
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                local,
                System.IO.Path.Combine(local, "Programs"),
                System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow"),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            }.Where(r => !string.IsNullOrEmpty(r)).Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (var root in roots)
                foreach (var rel in RelativeCandidates(names, publisher))
                    AddFolder(System.IO.Path.Combine(root, rel));
        }

        // 3. Кэш установщика (WiX/Burn: ProgramData\Package Cache\{GUID})
        var (uninstallExe, _) = UninstallerLauncher.Split(target.UninstallString ?? "");
        if (uninstallExe is not null && uninstallExe.Contains(@"\Package Cache\", StringComparison.OrdinalIgnoreCase))
        {
            var cacheDir = System.IO.Path.GetDirectoryName(uninstallExe);
            if (cacheDir is not null) AddFolder(cacheDir);
        }

        // 4. Ярлыки: меню «Пуск», рабочий стол, панель задач
        ScanShortcuts(target, installDir, names, publisher, nameConflict, result, seenPaths, UsedByOthers);

        // 5. Реестр
        var regCandidates = new List<(RegistryHive, RegistryView, string)>();
        if (target.StillExists()) regCandidates.Add((target.Hive, target.View, target.SubKeyPath));
        if (!nameConflict)
        {
            foreach (var rel in RelativeCandidates(names, publisher))
            {
                var sub = @"SOFTWARE\" + rel;
                regCandidates.Add((RegistryHive.CurrentUser, RegistryView.Registry64, sub));
                regCandidates.Add((RegistryHive.LocalMachine, RegistryView.Registry64, sub));
                regCandidates.Add((RegistryHive.LocalMachine, RegistryView.Registry32, sub));
            }
        }
        foreach (var (hive, view, sub) in regCandidates)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var k = root.OpenSubKey(sub);
                if (k is null) continue;
                var display = Cleaner.RegistryDisplay(hive, view, sub);
                // HKLM 32/64 для HKCU совпадают; для HKLM — отфильтровываем одинаковые физические ключи
                if (!seenPaths.Add("reg:" + k.Name + (view == RegistryView.Registry32 ? "|32" : ""))) continue;
                result.Add(new Leftover(LeftoverKind.Registry, display, Hive: hive, View: view, SubKey: sub));
            }
            catch { }
        }

        return result;
    }

    private static void ScanShortcuts(UninstallEntry target, string? installDir, List<string> names, string? publisher,
        bool nameConflict, List<Leftover> result, HashSet<string> seen, Func<string, bool> usedByOthers)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var menuRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        };
        var flatRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            System.IO.Path.Combine(appData, @"Microsoft\Internet Explorer\Quick Launch"),
            System.IO.Path.Combine(appData, @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"),
        };

        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return;
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            bool PointsToApp(string lnk)
            {
                string? t = ShellHelper.ResolveShortcut(shell, lnk);
                if (string.IsNullOrWhiteSpace(t)) return false;
                if (installDir is not null && PathSafety.IsSameOrInside(t, installDir)) return true;
                // Ярлык «повис» (цель удалена) и называется как программа
                var title = System.IO.Path.GetFileNameWithoutExtension(lnk);
                return !File.Exists(t) && !Directory.Exists(t) &&
                       names.Any(n => title.Equals(n, StringComparison.OrdinalIgnoreCase) || title.Equals(target.DisplayName, StringComparison.OrdinalIgnoreCase));
            }

            void AddShortcut(string lnk)
            {
                if (seen.Add(lnk)) result.Add(new Leftover(LeftoverKind.Shortcut, lnk, lnk));
            }

            foreach (var root in menuRoots.Where(Directory.Exists))
            {
                // Папки программы в меню «Пуск»
                if (!nameConflict)
                {
                    foreach (var rel in RelativeCandidates(names, publisher))
                    {
                        var dir = System.IO.Path.Combine(root, rel);
                        if (Directory.Exists(dir) && !PathSafety.IsProtected(dir) && seen.Add(dir))
                            result.Add(new Leftover(LeftoverKind.Folder, dir, dir));
                    }
                }
                foreach (var lnk in SafeFiles(root, "*.lnk", recursive: true))
                {
                    if (result.Any(r => r.Kind == LeftoverKind.Folder && r.Path is not null && PathSafety.IsSameOrInside(lnk, r.Path))) continue;
                    if (PointsToApp(lnk)) AddShortcut(lnk);
                }
            }
            foreach (var root in flatRoots.Where(Directory.Exists))
                foreach (var lnk in SafeFiles(root, "*.lnk", recursive: false))
                    if (PointsToApp(lnk)) AddShortcut(lnk);
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    private static IEnumerable<string> RelativeCandidates(List<string> names, string? publisher)
    {
        foreach (var n in names)
        {
            yield return n;
            if (publisher is not null && IsUsableName(publisher) && !publisher.Equals(n, StringComparison.OrdinalIgnoreCase))
                yield return System.IO.Path.Combine(publisher, n);
        }
    }

    private static bool IsUsableName(string n) =>
        n.Length >= 3 && !PathSafety.ReservedNames.Contains(n) && n.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) < 0;

    private static IEnumerable<string> SafeFiles(string dir, string pattern, bool recursive)
    {
        try
        {
            return Directory.EnumerateFiles(dir, pattern, new EnumerationOptions
            { RecurseSubdirectories = recursive, IgnoreInaccessible = true }).ToList();
        }
        catch { return []; }
    }

    /// <summary>Удаляет выбранные остатки; пустые родительские папки/ключи издателя тоже убираются.</summary>
    public static (int Ok, int Reboot, int Failed) Delete(IEnumerable<Leftover> items, IOperationLog log)
    {
        int ok = 0, reboot = 0, failed = 0;
        void Count(CleanResult r)
        {
            switch (r)
            {
                case CleanResult.Deleted or CleanResult.NotFound: ok++; break;
                case CleanResult.ScheduledOnReboot: reboot++; break;
                default: failed++; break;
            }
        }

        foreach (var item in items)
        {
            switch (item.Kind)
            {
                case LeftoverKind.Folder:
                    log.SetStatus(L.F("Удаление: {0}", item.Path));
                    Count(Cleaner.DeleteDirectory(item.Path!, log));
                    RemoveEmptyParent(item.Path!, log);
                    break;
                case LeftoverKind.Shortcut:
                    Count(Cleaner.DeleteFile(item.Path!, log));
                    RemoveEmptyParent(item.Path!, log);
                    break;
                case LeftoverKind.Registry:
                    Count(Cleaner.DeleteRegistryKey(item.Hive, item.View, item.SubKey!, log));
                    RemoveEmptyParentKey(item.Hive, item.View, item.SubKey!, log);
                    break;
            }
        }
        return (ok, reboot, failed);
    }

    private static void RemoveEmptyParent(string path, IOperationLog log)
    {
        try
        {
            var parent = System.IO.Path.GetDirectoryName(path);
            if (parent is null || PathSafety.IsProtected(parent) || !Directory.Exists(parent)) return;
            if (Directory.EnumerateFileSystemEntries(parent).Any()) return;
            Directory.Delete(parent);
            log.Log(LogKind.Success, L.F("Удалена пустая папка: {0}", parent));
        }
        catch { }
    }

    private static void RemoveEmptyParentKey(RegistryHive hive, RegistryView view, string subKey, IOperationLog log)
    {
        var idx = subKey.LastIndexOf('\\');
        if (idx <= 0) return;
        var parent = subKey[..idx];
        // Только ключ издателя вида SOFTWARE\<Издатель>
        if (parent.Count(c => c == '\\') != 1 || !parent.StartsWith(@"SOFTWARE\", StringComparison.OrdinalIgnoreCase)) return;
        if (PathSafety.ReservedNames.Contains(parent[9..])) return;
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using (var k = root.OpenSubKey(parent))
            {
                if (k is null || k.SubKeyCount > 0 || k.ValueCount > 0) return;
            }
            root.DeleteSubKey(parent, false);
            log.Log(LogKind.Success, L.F("Удалён пустой ключ: {0}", Cleaner.RegistryDisplay(hive, view, parent)));
        }
        catch { }
    }
}

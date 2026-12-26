using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using FullUtilities.Core;
using FullUtilities.UI;
using Microsoft.Win32;

namespace FullUtilities.Services;

public enum StartupKind { Registry, Folder }

/// <summary>Программа в автозагрузке Windows.</summary>
public sealed class StartupEntry : ObservableObject, ISearchable
{
    private bool _enabled;
    private bool _isMatch;

    public required string Name { get; init; }
    public required string Command { get; init; }
    public string? FilePath { get; init; }
    public string Publisher { get; init; } = "";
    public required string Location { get; init; }
    public StartupKind Kind { get; init; }
    public bool IsRunning { get; init; }
    public ImageSource? Icon { get; set; }

    // Где хранится запись
    public RegistryHive Hive { get; init; }
    public RegistryView View { get; init; }
    public string? RunKey { get; init; }
    public string? ValueName { get; init; }
    public string? FolderFile { get; init; }

    // Где хранится признак «включено/отключено» (как в Диспетчере задач Windows)
    public RegistryHive ApprovedHive { get; init; }
    public required string ApprovedKey { get; init; }
    public required string ApprovedValue { get; init; }

    public bool Enabled
    {
        get => _enabled;
        set { if (Set(ref _enabled, value)) { OnPropertyChanged(nameof(StateText)); OnPropertyChanged(nameof(StateBrushKey)); } }
    }

    public string StateText => Enabled ? L.T("Включено") : L.T("Отключено");
    public string StateBrushKey => Enabled ? "B.Success" : "B.TextMuted";
    public string RunningText => IsRunning ? L.T("работает сейчас") : "";
    public string PublisherText => string.IsNullOrWhiteSpace(Publisher) ? L.T("Издатель неизвестен") : Publisher;
    public string SearchText => $"{Name} {Publisher} {Command}";
    public bool IsMatch { get => _isMatch; set => Set(ref _isMatch, value); }
}

/// <summary>
/// Автозагрузка: ключи Run (текущий пользователь и все пользователи, 64/32 бит) и папки «Автозагрузка».
/// Включение/отключение — через StartupApproved, как это делает Диспетчер задач Windows.
/// </summary>
public static class StartupService
{
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static List<StartupEntry> Load()
    {
        var running = new HashSet<string>(Process.GetProcesses().Select(p => { try { return p.ProcessName; } catch { return ""; } }),
            StringComparer.OrdinalIgnoreCase);
        var list = new List<StartupEntry>();

        var runKeys = new (RegistryHive Hive, RegistryView View, string Key, string ApprovedName, string Label)[]
        {
            (RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Run", "Run", L.T("Реестр · текущий пользователь")),
            (RegistryHive.LocalMachine, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Run", "Run", L.T("Реестр · все пользователи")),
            (RegistryHive.LocalMachine, RegistryView.Registry32, @"Software\Microsoft\Windows\CurrentVersion\Run", "Run32", L.T("Реестр · все пользователи (32-бит)")),
        };
        foreach (var (hive, view, key, approvedName, label) in runKeys)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var k = root.OpenSubKey(key);
                if (k is null) continue;
                foreach (var name in k.GetValueNames())
                {
                    if (string.IsNullOrEmpty(name) || k.GetValue(name) is not string cmd || string.IsNullOrWhiteSpace(cmd)) continue;
                    var (file, _) = UninstallerLauncher.Split(cmd);
                    list.Add(Create(name, cmd, file, L.T(label), StartupKind.Registry, running,
                        hive, view, key, name, null, hive, Approved + approvedName, name));
                }
            }
            catch { }
        }

        var folders = new (string Dir, RegistryHive ApprovedHive, string Label)[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.Startup), RegistryHive.CurrentUser, L.T("Папка «Автозагрузка» · текущий пользователь")),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), RegistryHive.LocalMachine, L.T("Папка «Автозагрузка» · все пользователи")),
        };
        dynamic? shell = null;
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t is not null) shell = Activator.CreateInstance(t);
            foreach (var (dir, approvedHive, label) in folders)
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                foreach (var f in Directory.GetFiles(dir).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                {
                    string? target = f;
                    if (f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && shell is not null)
                        target = (string?)ShellHelper.ResolveShortcut(shell, f);
                    list.Add(Create(Path.GetFileNameWithoutExtension(f), target ?? f, target, L.T(label), StartupKind.Folder, running,
                        default, default, null, null, f, approvedHive, Approved + "StartupFolder", Path.GetFileName(f)));
                }
            }
        }
        finally
        {
            if (shell is not null) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }

        return list.OrderByDescending(e => e.Enabled).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static StartupEntry Create(string name, string cmd, string? file, string location, StartupKind kind, HashSet<string> running,
        RegistryHive hive, RegistryView view, string? runKey, string? valueName, string? folderFile,
        RegistryHive approvedHive, string approvedKey, string approvedValue)
    {
        string publisher = "";
        var display = name;
        var exists = !string.IsNullOrWhiteSpace(file) && File.Exists(file);
        if (exists)
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(file!);
                publisher = info.CompanyName ?? "";
                if (!string.IsNullOrWhiteSpace(info.FileDescription) && name.Length > 30) display = info.FileDescription!;
            }
            catch { }
        }
        var entry = new StartupEntry
        {
            Name = display,
            Command = cmd,
            FilePath = exists ? file : null,
            Publisher = publisher,
            Location = location,
            Kind = kind,
            IsRunning = exists && running.Contains(Path.GetFileNameWithoutExtension(file!)),
            Hive = hive,
            View = view,
            RunKey = runKey,
            ValueName = valueName,
            FolderFile = folderFile,
            ApprovedHive = approvedHive,
            ApprovedKey = approvedKey,
            ApprovedValue = approvedValue,
        };
        entry.Enabled = ReadEnabled(entry);
        return entry;
    }

    /// <summary>Нет записи в StartupApproved — включено; первый байт 02/06 — включено, 03/07 — отключено.</summary>
    private static bool ReadEnabled(StartupEntry e)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(e.ApprovedHive, RegistryView.Registry64);
            using var k = root.OpenSubKey(e.ApprovedKey);
            return k?.GetValue(e.ApprovedValue) is not byte[] { Length: > 0 } data || (data[0] & 1) == 0;
        }
        catch { return true; }
    }

    public static bool SetEnabled(StartupEntry e, bool enabled)
    {
        try
        {
            var data = new byte[12];
            data[0] = (byte)(enabled ? 0x02 : 0x03);
            if (!enabled) BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(data, 4);
            using var root = RegistryKey.OpenBaseKey(e.ApprovedHive, RegistryView.Registry64);
            using var k = root.CreateSubKey(e.ApprovedKey, writable: true);
            k.SetValue(e.ApprovedValue, data, RegistryValueKind.Binary);
            e.Enabled = enabled;
            AppLog.Info("startup.toggle", $"{(enabled ? L.T("Автозагрузка включена") : L.T("Автозагрузка отключена"))}: {e.Name}");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error("startup.toggle", L.F("Не удалось изменить автозагрузку «{0}»", e.Name), ex);
            return false;
        }
    }

    /// <summary>Полностью убирает программу из автозагрузки (запись реестра или ярлык в папке).</summary>
    public static bool Remove(StartupEntry e)
    {
        try
        {
            if (e.Kind == StartupKind.Registry && e.RunKey is not null && e.ValueName is not null)
            {
                using var root = RegistryKey.OpenBaseKey(e.Hive, e.View);
                using var k = root.OpenSubKey(e.RunKey, writable: true);
                k?.DeleteValue(e.ValueName, throwOnMissingValue: false);
            }
            else if (e.FolderFile is not null && File.Exists(e.FolderFile))
            {
                File.Delete(e.FolderFile);
            }
            using (var root = RegistryKey.OpenBaseKey(e.ApprovedHive, RegistryView.Registry64))
            using (var k = root.OpenSubKey(e.ApprovedKey, writable: true))
                k?.DeleteValue(e.ApprovedValue, throwOnMissingValue: false);
            AppLog.Info("startup.remove", L.F("Убрано из автозагрузки: {0} ({1})", e.Name, e.Command));
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error("startup.remove", L.F("Не удалось убрать «{0}» из автозагрузки", e.Name), ex);
            return false;
        }
    }
}

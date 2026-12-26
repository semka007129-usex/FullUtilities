using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace FullUtilities.Services.Security;

/// <summary>
/// Агент активной защиты (FullUtilities.exe --agent). Работает в фоне без окна программы,
/// показывает значок в трее и уведомления. Запускается заданием Планировщика при входе в Windows.
/// </summary>
public static class ProtectionAgent
{
    private static readonly string[] TempExtensions = [".crdownload", ".part", ".partial", ".tmp", ".download", ".opdownload", ".!ut", ".aria2"];

    private static Application _app = null!;
    private static Mutex? _mutex;
    private static WinForms.NotifyIcon? _tray;
    private static ProtectionSettings _settings = new();
    private static DateTime _settingsStamp;

    private static readonly DispatcherTimer SettingsTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private static readonly DispatcherTimer BackgroundTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private static readonly DispatcherTimer AutorunTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private static readonly DispatcherTimer UsbTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private static readonly DispatcherTimer ThreatTimer = new() { Interval = TimeSpan.FromSeconds(60) };

    private static FileSystemWatcher? _downloads;
    private static readonly ConcurrentDictionary<string, DateTime> Pending = new(StringComparer.OrdinalIgnoreCase);
    private static HashSet<string>? _autorunBaseline;
    private static HashSet<string>? _usbKnown;
    private static HashSet<string>? _knownThreats;
    private static bool _threatCheckBusy;

    public static void Start(Application app)
    {
        _app = app;
        _mutex = new Mutex(true, ProtectionManager.AgentMutexName, out var created);
        if (!created) { app.Shutdown(); return; }

        _settings = ProtectionSettings.Load();
        _settingsStamp = Stamp();
        if (!_settings.AnyFeature) { Stop(); return; }

        _tray = Notifier.CreateTrayIcon(L.T("FullUtilities — активная защита"));
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add(L.T("Открыть FullUtilities"), null, (_, _) => Notifier.OpenMainApp());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(L.T("Приостановить защиту до следующего входа в Windows"), null, (_, _) => Stop());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => Notifier.OpenMainApp();

        SettingsTimer.Tick += (_, _) => ReloadSettings();
        BackgroundTimer.Tick += (_, _) => CheckBackgroundScan();
        AutorunTimer.Tick += (_, _) => CheckAutoruns();
        UsbTimer.Tick += (_, _) => CheckUsb();
        ThreatTimer.Tick += async (_, _) => await CheckThreatsAsync();
        SettingsTimer.Start();
        ApplyFeatures();
        AppLog.Info("protection.agent", L.F("Активная защита запущена · включено функций: {0}", _settings.EnabledCount));
    }

    private static DateTime Stamp() =>
        File.Exists(ProtectionSettings.FilePath) ? File.GetLastWriteTimeUtc(ProtectionSettings.FilePath) : DateTime.MinValue;

    private static void ReloadSettings()
    {
        // Язык программы сменили — перезапускаемся, чтобы уведомления были на новом языке
        if (AppSettings.Load().Language != Core.L.Language)
        {
            Stop(restart: true);
            return;
        }

        var stamp = Stamp();
        if (stamp == _settingsStamp) return;
        _settingsStamp = stamp;
        _settings = ProtectionSettings.Load();
        if (!_settings.AnyFeature) { Stop(); return; }
        ApplyFeatures();
    }

    private static void ApplyFeatures()
    {
        // Проверка загрузок
        if (_settings.DownloadsGuard && _downloads is null) StartDownloadsGuard();
        else if (!_settings.DownloadsGuard && _downloads is not null) { _downloads.Dispose(); _downloads = null; }

        Toggle(BackgroundTimer, _settings.BackgroundScan);

        if (_settings.AutorunGuard) { _autorunBaseline ??= AutorunSnapshot(); AutorunTimer.Start(); }
        else { AutorunTimer.Stop(); _autorunBaseline = null; }

        if (_settings.UsbGuard) { _usbKnown ??= RemovableDrives(); UsbTimer.Start(); }
        else { UsbTimer.Stop(); _usbKnown = null; }

        if (_settings.ThreatAlerts) { ThreatTimer.Start(); _ = CheckThreatsAsync(); }
        else { ThreatTimer.Stop(); _knownThreats = null; }

        if (_tray is not null) _tray.Text = L.F("FullUtilities — активная защита ({0} из 5)", _settings.EnabledCount);
    }

    private static void Toggle(DispatcherTimer t, bool on)
    {
        if (on) t.Start(); else t.Stop();
    }

    private static void Stop(bool restart = false)
    {
        foreach (var t in new[] { SettingsTimer, BackgroundTimer, AutorunTimer, UsbTimer, ThreatTimer }) t.Stop();
        _downloads?.Dispose();
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); }
        try { _mutex?.ReleaseMutex(); } catch { }
        _mutex?.Dispose();
        AppLog.Info("protection.agent", restart ? L.T("Активная защита перезапускается") : L.T("Активная защита остановлена"));
        if (restart) ProtectionManager.StartAgent();
        _app.Shutdown();
    }

    private static void Notify(string title, string text, bool warning)
    {
        AppLog.Write(warning ? LogLevel.Warning : LogLevel.Info, warning ? "threat.found" : "protection.alert", $"{title}: {text}");
        if (!_settings.Notifications || _tray is null) return;
        _app.Dispatcher.BeginInvoke(() => Notifier.Show(_tray, title, text, warning));
    }

    // ---------------- Проверка загрузок браузера ----------------

    private static void StartDownloadsGuard()
    {
        var dir = ShellHelper.DownloadsFolder;
        if (!Directory.Exists(dir)) return;
        _downloads = new FileSystemWatcher(dir)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
        };
        _downloads.Created += (_, e) => Enqueue(e.FullPath);
        _downloads.Renamed += (_, e) => Enqueue(e.FullPath); // браузеры переименовывают .crdownload в итоговое имя
        _downloads.EnableRaisingEvents = true;
    }

    private static void Enqueue(string path)
    {
        if (TempExtensions.Any(x => path.EndsWith(x, StringComparison.OrdinalIgnoreCase))) return;
        if (Pending.TryGetValue(path, out var t) && DateTime.Now - t < TimeSpan.FromSeconds(30)) return;
        Pending[path] = DateTime.Now;
        _ = Task.Run(() => CheckDownloadAsync(path));
    }

    private static async Task CheckDownloadAsync(string path)
    {
        // Ждём, пока браузер допишет файл (размер перестанет меняться)
        long last = -1;
        for (var i = 0; i < 900; i++)
        {
            await Task.Delay(2000);
            if (!File.Exists(path))
            {
                await ReportBlockedDownloadAsync(path); // файл мог сразу удалить Защитник
                return;
            }
            try
            {
                var size = new FileInfo(path).Length;
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { }
                if (size == last) break;
                last = size;
            }
            catch (IOException) { last = -1; }
            catch (UnauthorizedAccessException) { await ReportBlockedDownloadAsync(path); return; }
        }

        var outcome = await DefenderService.ScanPathAsync(path, CancellationToken.None);
        if (outcome.Result == ScanResult.Threats || !File.Exists(path))
            await ReportBlockedDownloadAsync(path);
    }

    private static async Task ReportBlockedDownloadAsync(string path)
    {
        await Task.Delay(3000);
        var threats = await DefenderService.GetThreatsAsync();
        var t = threats.FirstOrDefault(x => string.Equals(x.FilePath, path, StringComparison.OrdinalIgnoreCase));
        if (t is null) return;
        _knownThreats?.Add(t.Id);
        Notify(L.T("Опасный файл в загрузках"),
            $"{Path.GetFileName(path)}\n{t.TypeName}: {t.Name}\n{(t.IsActive ? L.T("Откройте FullUtilities → Антивирус → Уровень угрозы") : t.StatusText)}", true);
    }

    // ---------------- Фоновая проверка компьютера ----------------

    private static void CheckBackgroundScan()
    {
        var state = AgentState.Load();
        var interval = TimeSpan.FromHours(Math.Clamp(_settings.BackgroundScanHours, 1, 168));
        if (state.LastBackgroundScan is null)
        {
            // Первая фоновая проверка — через 10 минут после включения
            state.LastBackgroundScan = DateTime.Now - interval + TimeSpan.FromMinutes(10);
            state.Save();
            return;
        }
        if (DateTime.Now - state.LastBackgroundScan < interval) return;
        if (ScanJob.IsRunning(out _)) return;
        if (ScanJob.Start(ScanKind.Quick, null, origin: "background"))
        {
            state.LastBackgroundScan = DateTime.Now;
            state.Save();
        }
    }

    // ---------------- Контроль автозагрузки ----------------

    private static readonly (RegistryHive Hive, RegistryView View, string Key)[] RunKeys =
    [
        (RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Run"),
        (RegistryHive.LocalMachine, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Run"),
        (RegistryHive.LocalMachine, RegistryView.Registry32, @"Software\Microsoft\Windows\CurrentVersion\Run"),
    ];

    private static HashSet<string> AutorunSnapshot()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (hive, view, key) in RunKeys)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var k = root.OpenSubKey(key);
                if (k is null) continue;
                foreach (var name in k.GetValueNames()) set.Add($"{name}\u0001{k.GetValue(name)}");
            }
            catch { }
        }
        foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Startup), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup) })
        {
            try
            {
                if (Directory.Exists(dir))
                    foreach (var f in Directory.GetFiles(dir)) set.Add($"{Path.GetFileNameWithoutExtension(f)}\u0001{f}");
            }
            catch { }
        }
        return set;
    }

    private static void CheckAutoruns()
    {
        var now = AutorunSnapshot();
        if (_autorunBaseline is not null)
        {
            var temp = Path.GetTempPath();
            foreach (var added in now.Except(_autorunBaseline))
            {
                var parts = added.Split('\u0001');
                var suspicious = parts[1].Contains(temp, StringComparison.OrdinalIgnoreCase) ||
                                 parts[1].Contains(@"\Temp\", StringComparison.OrdinalIgnoreCase);
                Notify(suspicious ? L.T("Подозрительная программа в автозагрузке") : L.T("Новая программа в автозагрузке"),
                    L.F("«{0}» будет запускаться вместе с Windows.\n{1}", parts[0], parts[1]), suspicious);
            }
        }
        _autorunBaseline = now;
    }

    // ---------------- Флешки и внешние диски ----------------

    private static HashSet<string> RemovableDrives()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType == DriveType.Removable && d.IsReady) set.Add($"{d.Name}|{d.VolumeLabel}|{d.TotalSize}");
            }
            catch { }
        }
        return set;
    }

    private static void CheckUsb()
    {
        var now = RemovableDrives();
        if (_usbKnown is not null)
        {
            foreach (var added in now.Except(_usbKnown))
            {
                var root = added.Split('|')[0];
                _ = Task.Run(async () =>
                {
                    var outcome = await DefenderService.ScanPathAsync(root, CancellationToken.None);
                    if (outcome.Result == ScanResult.Threats)
                        Notify(L.T("Угрозы на внешнем носителе"), L.F("На носителе {0} обнаружены угрозы. Откройте FullUtilities → Антивирус.", root), true);
                    else if (outcome.Result == ScanResult.Clean)
                        Notify(L.T("Носитель проверен"), L.F("{0} — угроз не обнаружено.", root), false);
                });
            }
        }
        _usbKnown = now;
    }

    // ---------------- Угрозы, найденные Защитником ----------------

    private static async Task CheckThreatsAsync()
    {
        if (_threatCheckBusy) return;
        _threatCheckBusy = true;
        try
        {
            var threats = await DefenderService.GetThreatsAsync();
            var ids = threats.Select(t => t.Id).ToHashSet();
            if (_knownThreats is not null)
            {
                foreach (var t in threats.Where(t => !_knownThreats.Contains(t.Id)))
                    Notify(L.F("Обнаружена угроза: {0}", t.TypeName), $"{t.Name}\n{t.Location}\n{t.StatusText}", true);
            }
            _knownThreats = ids;
        }
        catch { }
        finally { _threatCheckBusy = false; }
    }
}

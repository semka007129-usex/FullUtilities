using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using FullUtilities.Services;
using FullUtilities.Setup;

namespace FullUtilities.Modules.Diagnostics;

internal static class InstallerChecks
{
    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException("Installer: " + message);
    }

    private static byte[] Digest(string path)
    {
        using var stream = File.OpenRead(path);
        return SHA256.HashData(stream);
    }

    private sealed class Sandbox(string root) : Installer.IInstallation, IProgress<(double Percent, string Text)>
    {
        public readonly string Dir = Path.Combine(root, "Program Files", "FullUtilities");
        public string Target => Path.Combine(Dir, "FullUtilities.exe");
        private readonly string _settings = Path.Combine(root, "settings.json");
        private readonly Dictionary<Environment.SpecialFolder, string?> _links = [];
        private IReadOnlyDictionary<string, object> _entry = new Dictionary<string, object>();
        private readonly List<double> _progress = [];
        private string? _log;

        public void Prepare(string target)
        {
            Check(target == Target, "unexpected target");
            Check(File.Exists(target) == (_entry.Count > 0), "initial install or update state");
        }

        public void Register(string key, IReadOnlyDictionary<string, object> values)
        {
            Check(key == @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\FullUtilities", "registration key");
            _entry = values;
        }

        public void SetShortcut(Environment.SpecialFolder folder, string? target) => _links[folder] = target;
        public AppSettings LoadSettings() => File.Exists(_settings)
            ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settings))!
            : new AppSettings();
        public void SaveSettings(AppSettings settings) => File.WriteAllText(_settings, JsonSerializer.Serialize(settings));
        public void Log(string message) => _log = message;

        public void Report((double Percent, string Text) update)
        {
            Check(update.Percent >= _progress.LastOrDefault() && update.Percent <= 100, "non-monotonic progress");
            Check(!string.IsNullOrWhiteSpace(update.Text), "empty progress text");
            _progress.Add(update.Percent);
        }

        public async Task Install(string package, string version, bool desktop, bool startMenu, string language)
        {
            _progress.Clear();
            _log = null;
            var before = Digest(package);
            Check(FileVersionInfo.GetVersionInfo(package).ProductVersion == version, "source product version");
            await Installer.InstallPackageAsync(package, version, Dir, desktop, startMenu, language, this, this);
            Check(before.SequenceEqual(Digest(Target)), "copied package differs");
            Check(FileVersionInfo.GetVersionInfo(Target).FileVersion == version + ".0", "installed file version");
            Check(_progress[^1] == 100 && _progress.Any(p => p > 5 && p < 85), "incomplete progress");
            Check(_log?.Contains(version) == true && _log.Contains(Dir), "install log");
            Check(Equals(_entry["DisplayVersion"], version) && Equals(_entry["DisplayName"], "FullUtilities")
                && Equals(_entry["Publisher"], "mrsemkaz"), "product metadata");
            Check(Equals(_entry["InstallLocation"], Dir) && Equals(_entry["DisplayIcon"], $"\"{Target}\",0")
                && Equals(_entry["UninstallString"], $"\"{Target}\" --uninstall"), "quoted paths");
            Check(Equals(_entry["EstimatedSize"], (int)(new FileInfo(Target).Length / 1024))
                && Equals(_entry["NoModify"], 1) && Equals(_entry["NoRepair"], 1), "numeric metadata");
            Check(_links[Environment.SpecialFolder.CommonPrograms] == (startMenu ? Target : null)
                && _links[Environment.SpecialFolder.DesktopDirectory] == (desktop ? Target : null), "shortcut options");
            Check(LoadSettings().Language == language, "selected language");
        }
    }

    public static async Task Run(string setupExe, string oldSetupExe, string isolatedDir)
    {
        var root = Directory.CreateDirectory(Path.GetFullPath(isolatedDir));
        Check(!root.Attributes.HasFlag(FileAttributes.ReparsePoint) && !root.EnumerateFileSystemInfos().Any(),
            "expected an empty isolated directory");
        Check(Installer.Version == "3.0.0", "assembly version");

        var clean = new Sandbox(Directory.CreateDirectory(Path.Combine(root.FullName, "clean")).FullName);
        await clean.Install(setupExe, Installer.Version, true, true, "ru");

        // Предыдущая версия представлена настоящим пакетом и записью регистрации.
        // Для обоих пакетов выполняется текущий алгоритм копирования, EXE не запускаются.
        var update = new Sandbox(Directory.CreateDirectory(Path.Combine(root.FullName, "upgrade")).FullName);
        await update.Install(oldSetupExe, "2.2.0", true, false, "ru");
        var preferences = update.LoadSettings();
        preferences.Theme = "light";
        preferences.SidebarCollapsed = true;
        preferences.LastModule = "pcinfo";
        preferences.Width = 1087;
        update.SaveSettings(preferences);
        await update.Install(setupExe, Installer.Version, false, true, "en");
        preferences.Language = "en";
        Check(JsonSerializer.Serialize(update.LoadSettings()) == JsonSerializer.Serialize(preferences),
            "upgrade changed existing preferences");
    }
}

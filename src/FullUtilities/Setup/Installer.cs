using System.Diagnostics;
using System.IO;
using System.Text;
using FullUtilities.Services;
using FullUtilities.Services.Security;
using Microsoft.Win32;

namespace FullUtilities.Setup;

/// <summary>
/// Установка и удаление программы. Установщик — это сам FullUtilities.exe (сборка со встроенным .NET),
/// запущенный под именем, содержащим «Setup», или с ключом --setup. Деинсталлятор — FullUtilities.exe --uninstall.
/// </summary>
public static class Installer
{
    public const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\FullUtilities";
    public const string Publisher = "mrsemkaz";
    public const string ExeName = "FullUtilities.exe";

    public static string Version => typeof(Installer).Assembly.GetName().Version?.ToString(3) ?? "";
    internal static bool IsRegisteredCopy => Installed() is { } registered &&
        string.Equals(Path.GetFullPath(Path.Combine(registered.Dir, ExeName)), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);

    public static string DefaultDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FullUtilities");

    private static string StartMenuShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "FullUtilities.lnk");

    private static string DesktopShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "FullUtilities.lnk");

    /// <summary>Установленная версия и папка (или null, если программа не установлена).</summary>
    public static (string Dir, string Version)? Installed()
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var k = root.OpenSubKey(UninstallKey);
            if (k?.GetValue("InstallLocation") is string dir && File.Exists(Path.Combine(dir, ExeName)))
                return (dir, k.GetValue("DisplayVersion") as string ?? "");
        }
        catch { }
        return null;
    }

    /// <summary>Запуск из установочного файла (имя содержит «setup») или с ключом --setup.</summary>
    public static bool IsSetupMode(string[] args) =>
        args.Contains("--setup") ||
        Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "").Contains("setup", StringComparison.OrdinalIgnoreCase);

    public static Task InstallAsync(string dir, bool desktop, bool startMenu, string language, IProgress<(double Percent, string Text)> progress) =>
        InstallPackageAsync(Environment.ProcessPath ?? throw new InvalidOperationException("Process path unknown"),
            Version, dir, desktop, startMenu, language, progress, new WindowsInstallation());

    // Установка работает с реальным файлом пакета. Системные действия отделены от копирования
    // и формирования данных, чтобы проверка обновления не затрагивала установленную программу.
    internal interface IInstallation
    {
        void Prepare(string target);
        void Register(string key, IReadOnlyDictionary<string, object> values);
        void SetShortcut(Environment.SpecialFolder folder, string? target);
        AppSettings LoadSettings();
        void SaveSettings(AppSettings settings);
        void Log(string message);
    }

    internal static async Task InstallPackageAsync(string source, string version, string dir, bool desktop,
        bool startMenu, string language, IProgress<(double Percent, string Text)> progress, IInstallation system)
    {
        progress.Report((2, L.T("Подготовка…")));
        var target = Path.Combine(dir, ExeName);
        system.Prepare(target);
        Directory.CreateDirectory(dir);

        // Копирование с отображением прогресса
        progress.Report((5, L.T("Копирование файлов программы…")));
        await Task.Run(() =>
        {
            using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var output = new FileStream(target, FileMode.Create, FileAccess.Write);
            var buffer = new byte[1 << 20];
            long total = input.Length, done = 0;
            int n;
            while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                output.Write(buffer, 0, n);
                done += n;
                progress.Report((5 + 80.0 * done / total, L.F("Копирование файлов программы… {0} из {1}", Format.Size(done), Format.Size(total))));
            }
        });

        progress.Report((88, L.T("Регистрация программы в Windows…")));
        system.Register(UninstallKey, new Dictionary<string, object>
        {
            ["DisplayName"] = "FullUtilities",
            ["DisplayVersion"] = version,
            ["Publisher"] = Publisher,
            ["DisplayIcon"] = $"\"{target}\",0",
            ["InstallLocation"] = dir,
            ["UninstallString"] = $"\"{target}\" --uninstall",
            ["InstallDate"] = DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture),
            ["EstimatedSize"] = (int)(new FileInfo(target).Length / 1024),
            ["NoModify"] = 1,
            ["NoRepair"] = 1,
            ["URLInfoAbout"] = AboutUrl,
            ["HelpLink"] = AboutUrl
        });

        progress.Report((93, L.T("Создание ярлыков…")));
        system.SetShortcut(Environment.SpecialFolder.CommonPrograms, startMenu ? target : null);
        system.SetShortcut(Environment.SpecialFolder.DesktopDirectory, desktop ? target : null);

        // Язык, выбранный в установщике, становится языком программы
        var settings = system.LoadSettings();
        settings.Language = language;
        system.SaveSettings(settings);

        system.Log(L.F("Установлена версия {0} в {1}", version, dir));
        progress.Report((100, L.T("Готово")));
    }

    private sealed class WindowsInstallation : IInstallation
    {
        public void Prepare(string target)
        {
            // Закрываем только экземпляры, которые блокируют заменяемый файл.
            if (!File.Exists(target)) return;
            var fullPath = Path.GetFullPath(target);
            foreach (var process in Process.GetProcessesByName("FullUtilities"))
            {
                using (process)
                {
                    if (process.Id == Environment.ProcessId) continue;
                    try
                    {
                        if (!string.Equals(process.MainModule?.FileName, fullPath, StringComparison.OrdinalIgnoreCase)) continue;
                        process.Kill();
                        process.WaitForExit(5000);
                    }
                    catch { }
                }
            }
        }

        public void Register(string key, IReadOnlyDictionary<string, object> values)
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var entry = root.CreateSubKey(key, writable: true);
            foreach (var (name, value) in values)
                entry.SetValue(name, value, value is int ? RegistryValueKind.DWord : RegistryValueKind.String);
        }

        public void SetShortcut(Environment.SpecialFolder folder, string? target)
        {
            var link = folder == Environment.SpecialFolder.CommonPrograms ? StartMenuShortcut : DesktopShortcut;
            if (target is null) TryDelete(link);
            else TryShortcut(link, target);
        }

        public AppSettings LoadSettings() => AppSettings.Load();
        public void SaveSettings(AppSettings settings) => settings.Save();
        public void Log(string message) => AppLog.Info("setup.install", message);
    }

    private const string AboutUrl = "https://t.me/mrsemkaz";

    /// <summary>
    /// Удаление: активная защита и фоновые процессы останавливаются, убираются ярлыки, запись в
    /// «Приложениях» и (по желанию) настройки; папка программы удаляется после закрытия окна.
    /// </summary>
    public static void Uninstall(bool removeData)
    {
        if (!IsRegisteredCopy) return;
        var dir = Path.GetDirectoryName(Environment.ProcessPath!)!;
        ProtectionManager.RemoveEverything();
        TryDelete(StartMenuShortcut);
        TryDelete(DesktopShortcut);
        TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "FullUtilities.lnk"));
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            root.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        }
        catch { }
        AppLog.Info("setup.uninstall", L.F("Программа удалена из {0}", dir));

        var extra = new List<string>();
        if (removeData)
        {
            extra.Add(AppSettings.DataDir);
            extra.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "FullUtilities"));
        }
        ScheduleDeletion(dir, extra);
    }

    /// <summary>Удаляет папку программы (и дополнительные папки), когда текущий процесс завершится.</summary>
    public static void ScheduleDeletion(string dir, IEnumerable<string> extraDirs)
    {
        var pid = Environment.ProcessId;
        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        // Ждём закрытия окна удаления (exe заблокирован, пока процесс жив), затем ещё пару секунд
        sb.AppendLine(":wait");
        sb.AppendLine($"tasklist /fi \"PID eq {pid}\" /nh | find \"{pid}\" >nul && (ping -n 2 127.0.0.1 >nul & goto wait)");
        sb.AppendLine("ping -n 3 127.0.0.1 >nul");
        sb.AppendLine($"del /q \"{Path.Combine(dir, ExeName)}\"");
        sb.AppendLine($"rmdir \"{dir}\"");
        foreach (var d in extraDirs) sb.AppendLine($"rmdir /s /q \"{d}\"");
        sb.AppendLine("(goto) 2>nul & del \"%~f0\"");
        var script = Path.Combine(Path.GetTempPath(), $"fullutilities_uninstall_{Guid.NewGuid():N}.cmd");
        File.WriteAllText(script, sb.ToString(), new UTF8Encoding(false));
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        });
    }

    private static void TryShortcut(string lnk, string target)
    {
        try { ShellHelper.CreateShortcut(lnk, target, L.T("FullUtilities — многофункциональная утилита")); } catch { }
    }

    private static void TryDelete(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); } catch { }
    }
}

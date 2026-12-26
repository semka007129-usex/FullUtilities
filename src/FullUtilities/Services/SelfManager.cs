using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace FullUtilities.Services;

/// <summary>Операции над самой программой FullUtilities: расположение, ярлык, деинсталляция.</summary>
public static class SelfManager
{
    public const string ProductName = "FullUtilities";

    public static string AppDir => PathSafety.Normalize(AppContext.BaseDirectory);

    public static string ExePath => Environment.ProcessPath ?? Path.Combine(AppDir, "FullUtilities.exe");

    public static bool IsAdministrator
    {
        get
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// <summary>Отладочная сборка из папки bin\ — её нельзя «деинсталлировать», иначе удалятся файлы сборки.</summary>
    public static bool IsDevelopmentBuild =>
        AppDir.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase) || AppDir.Contains(@"\obj\", StringComparison.OrdinalIgnoreCase);

    public static void CreateDesktopShortcut() =>
        ShellHelper.CreateShortcut(ShellHelper.DesktopShortcutPath, ExePath, L.T("FullUtilities — многофункциональная утилита"));

    /// <summary>Запись деинсталлятора, если программа была установлена инсталлятором (на будущее).</summary>
    private static UninstallEntry? FindInstallerEntry() =>
        UninstallRegistry.ReadAll().FirstOrDefault(e =>
            e.DisplayName.StartsWith(ProductName, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(e.UninstallString));

    /// <summary>
    /// Удаляет программу. Если она установлена инсталлятором — запускает его деинсталлятор,
    /// иначе через короткую паузу (после выхода) удаляет папку программы, ярлыки и настройки.
    /// Вызывающий код должен сразу завершить приложение.
    /// </summary>
    public static void ScheduleSelfUninstall()
    {
        // Останавливаем активную защиту и фоновые проверки, удаляем задание Планировщика
        Security.ProtectionManager.RemoveEverything();

        if (FindInstallerEntry() is { } entry)
        {
            var (file, args) = UninstallerLauncher.Split(entry.UninstallString!);
            if (file is not null) Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true });
            return;
        }

        var parent = Path.GetDirectoryName(AppDir);
        var shortcuts = new List<string>
        {
            ShellHelper.DesktopShortcutPath,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "FullUtilities.lnk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "FullUtilities.lnk"),
        };
        if (parent is not null) shortcuts.Add(Path.Combine(parent, "FullUtilities.lnk"));

        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("chcp 65001 >nul");
        sb.AppendLine(L.F("echo Удаление {0}...", ProductName));
        sb.AppendLine("timeout /t 2 /nobreak >nul");
        sb.AppendLine($"rmdir /s /q \"{AppDir}\"");
        foreach (var s in shortcuts) sb.AppendLine($"if exist \"{s}\" del /f /q \"{s}\"");
        sb.AppendLine($"rmdir /s /q \"{AppSettings.DataDir}\"");
        sb.AppendLine("(goto) 2>nul & del \"%~f0\"");

        var script = Path.Combine(Path.GetTempPath(), $"fullutilities_uninstall_{Guid.NewGuid():N}.cmd");
        File.WriteAllText(script, sb.ToString(), new UTF8Encoding(false));

        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
            root.DeleteSubKeyTree(@"Software\FullUtilities", false);
        }
        catch { }

        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        });
    }
}

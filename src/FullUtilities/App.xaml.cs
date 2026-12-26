using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using FullUtilities.Core;
using FullUtilities.Services;
using FullUtilities.Services.Security;

namespace FullUtilities;

/// <summary>
/// Режимы запуска:
///   FullUtilities.exe              — обычное окно программы;
///   FullUtilities.exe --agent      — активная защита в фоне (значок в трее, запускается при входе в Windows);
///   FullUtilities.exe --scan DIR   — фоновая проверка (продолжается, даже если окно программы закрыто).
/// </summary>
public partial class App : Application
{
    private static bool _background;
    private Mutex? _instance;

    protected override async void OnStartup(StartupEventArgs e)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // OEM-кодировки консольных утилит (chkdsk, DISM)
        L.Init();
        DispatcherUnhandledException += OnUnhandled;
        base.OnStartup(e);
        UI.Theme.Apply(AppSettings.Load().Theme); // до создания любых окон

        if (e.Args.Contains("--uninstall") && !Setup.Installer.IsRegisteredCopy)
        {
            Shutdown();
            return;
        }

        // Мастер удаления (запускается из «Приложений» Windows) и мастер установки (файл FullUtilities-Setup.exe)
        if (e.Args.Contains("--uninstall") || Setup.Installer.IsSetupMode(e.Args))
        {
            AppLog.Source = "setup";
            var mode = e.Args.Contains("--uninstall") ? Setup.SetupWindow.SetupMode.Uninstall : Setup.SetupWindow.SetupMode.Install;
            new Setup.SetupWindow(mode).Show();
            return;
        }

        if (e.Args.Contains("--agent"))
        {
            _background = true;
            AppLog.Source = "agent";
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ProtectionAgent.Start(this);
            return;
        }

        var scan = Array.IndexOf(e.Args, "--scan");
        if (scan >= 0 && scan + 1 < e.Args.Length)
        {
            _background = true;
            AppLog.Source = "scan";
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            await ScanWorker.RunAsync(e.Args[scan + 1]);
            Shutdown();
            return;
        }

        // Только одно окно программы: повторный запуск выводит существующее окно на передний план
        _instance = new Mutex(true, "FullUtilities.MainWindow", out var created);
        if (!created)
        {
            ActivateExisting();
            Shutdown();
            return;
        }

        L.RegisterXamlTranslation();
        AppLog.Prune();
        AppLog.Info("app.start", L.F("Программа запущена · версия {0} · язык: {1}",
            typeof(App).Assembly.GetName().Version?.ToString(3), L.IsEnglish ? "English" : L.T("Русский")));
        new MainWindow().Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (!_background && _instance is not null) AppLog.Info("app.exit", L.T("Программа закрыта"));
        base.OnExit(e);
    }

    /// <summary>Перезапуск окна программы (например, после смены языка).</summary>
    public static void Restart()
    {
        if (Current is App app && app._instance is { } m)
        {
            try { m.ReleaseMutex(); } catch { }
            m.Dispose();
            app._instance = null;
        }
        try { Process.Start(new ProcessStartInfo(SelfManager.ExePath) { UseShellExecute = true }); } catch { }
        Current.Shutdown();
    }

    private static void ActivateExisting()
    {
        var self = Environment.ProcessId;
        var other = Process.GetProcessesByName("FullUtilities")
            .FirstOrDefault(p => p.Id != self && p.MainWindowHandle != IntPtr.Zero);
        if (other is null) return;
        ShowWindow(other.MainWindowHandle, 9); // SW_RESTORE
        SetForegroundWindow(other.MainWindowHandle);
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            File.AppendAllText(Path.Combine(AppSettings.DataDir, "errors.log"), $"[{DateTime.Now:u}] {e.Exception}\n\n");
        }
        catch { }
        AppLog.Error("error", e.Exception.ToString().Split('\n')[0] + " @ " + (e.Exception.TargetSite?.DeclaringType?.Name ?? "?"));
        if (!_background)
            MessageBox.Show(L.F("Произошла ошибка:\n\n{0}", e.Exception.Message), "FullUtilities", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}

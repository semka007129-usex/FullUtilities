using System.Diagnostics;
using WinForms = System.Windows.Forms;

namespace FullUtilities.Services.Security;

/// <summary>
/// Уведомления Windows через значок в области уведомлений (в Windows 10/11 отображаются
/// как обычные всплывающие уведомления и попадают в Центр уведомлений).
/// </summary>
public static class Notifier
{
    private static System.Drawing.Icon AppIcon =>
        System.Drawing.Icon.ExtractAssociatedIcon(SelfManager.ExePath) ?? System.Drawing.SystemIcons.Shield;

    public static WinForms.NotifyIcon CreateTrayIcon(string tooltip)
    {
        var icon = new WinForms.NotifyIcon
        {
            Icon = AppIcon,
            Text = tooltip.Length > 63 ? tooltip[..63] : tooltip,
            Visible = true,
        };
        icon.BalloonTipClicked += (_, _) => OpenMainApp();
        return icon;
    }

    public static void Show(WinForms.NotifyIcon icon, string title, string text, bool warning) =>
        icon.ShowBalloonTip(10000, title, string.IsNullOrWhiteSpace(text) ? " " : text,
            warning ? WinForms.ToolTipIcon.Warning : WinForms.ToolTipIcon.Info);

    /// <summary>Одноразовое уведомление из процесса без постоянного значка (фоновая проверка).</summary>
    public static async Task ShowOnceAsync(string title, string text, bool warning)
    {
        using var icon = CreateTrayIcon("FullUtilities");
        Show(icon, title, text, warning);
        await Task.Delay(9000);
        icon.Visible = false;
    }

    public static void OpenMainApp()
    {
        try { Process.Start(new ProcessStartInfo(SelfManager.ExePath) { UseShellExecute = true }); } catch { }
    }
}

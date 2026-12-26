using System.Diagnostics;
using System.IO;

namespace FullUtilities.Services;

/// <summary>Работа с проводником и ярлыками.</summary>
public static class ShellHelper
{
    /// <summary>Открывает папку в проводнике (или выделяет файл/папку внутри родителя).</summary>
    public static bool Open(string? path, bool select = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            if (select && (File.Exists(path) || Directory.Exists(path)))
                Process.Start("explorer.exe", $"/select,\"{path}\"");
            else if (Directory.Exists(path))
                Process.Start("explorer.exe", $"\"{path}\"");
            else
                return false;
            return true;
        }
        catch { return false; }
    }

    public static void CreateShortcut(string lnkPath, string target, string? description = null, string? icon = null)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException(L.T("WScript.Shell недоступен"));
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic link = shell.CreateShortcut(lnkPath);
            link.TargetPath = target;
            link.WorkingDirectory = Path.GetDirectoryName(target);
            if (description is not null) link.Description = description;
            link.IconLocation = (icon ?? target) + ",0";
            link.Save();
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    /// <summary>Возвращает путь, на который указывает ярлык .lnk, или null.</summary>
    public static string? ResolveShortcut(dynamic shell, string lnkPath)
    {
        try { return (string?)shell.CreateShortcut(lnkPath).TargetPath; }
        catch { return null; }
    }

    /// <summary>Папка «Загрузки» текущего пользователя (с учётом переноса в другое место).</summary>
    public static string DownloadsFolder
    {
        get
        {
            var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p) == 0)
            {
                try { return System.Runtime.InteropServices.Marshal.PtrToStringUni(p) ?? ""; }
                finally { System.Runtime.InteropServices.Marshal.FreeCoTaskMem(p); }
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    public static string DesktopShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "FullUtilities.lnk");
}

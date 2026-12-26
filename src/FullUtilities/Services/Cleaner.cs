using System.IO;
using FullUtilities.Core;
using Microsoft.Win32;

namespace FullUtilities.Services;

public enum CleanResult { Deleted, NotFound, ScheduledOnReboot, Protected, Failed }

/// <summary>Окончательное удаление файлов, папок и ключей реестра с записью в журнал.</summary>
public static class Cleaner
{
    public static CleanResult DeleteDirectory(string path, IOperationLog? log = null)
    {
        if (!Directory.Exists(path)) return Report(log, CleanResult.NotFound, path);
        if (PathSafety.IsProtected(path)) return Report(log, CleanResult.Protected, path);

        try
        {
            ClearAttributes(path);
            Directory.Delete(path, recursive: true);
            return Report(log, CleanResult.Deleted, path);
        }
        catch (Exception)
        {
            // Часть файлов занята — удаляем что можем, остальное помечаем к удалению после перезагрузки.
            var scheduled = false;
            foreach (var file in SafeEnumerate(path, files: true))
            {
                try { File.Delete(file); }
                catch { scheduled |= Native.MoveFileEx(file, null, Native.MOVEFILE_DELAY_UNTIL_REBOOT); }
            }
            foreach (var dir in SafeEnumerate(path, files: false).OrderByDescending(d => d.Length).Append(path))
            {
                try { Directory.Delete(dir, false); }
                catch { scheduled |= Native.MoveFileEx(dir, null, Native.MOVEFILE_DELAY_UNTIL_REBOOT); }
            }
            if (!Directory.Exists(path)) return Report(log, CleanResult.Deleted, path);
            return Report(log, scheduled ? CleanResult.ScheduledOnReboot : CleanResult.Failed, path);
        }
    }

    public static CleanResult DeleteFile(string path, IOperationLog? log = null)
    {
        if (!File.Exists(path)) return Report(log, CleanResult.NotFound, path);
        try
        {
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
            return Report(log, CleanResult.Deleted, path);
        }
        catch
        {
            var ok = Native.MoveFileEx(path, null, Native.MOVEFILE_DELAY_UNTIL_REBOOT);
            return Report(log, ok ? CleanResult.ScheduledOnReboot : CleanResult.Failed, path);
        }
    }

    public static CleanResult DeleteRegistryKey(RegistryHive hive, RegistryView view, string subKey, IOperationLog? log = null)
    {
        var display = RegistryDisplay(hive, view, subKey);
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using (var probe = root.OpenSubKey(subKey))
                if (probe is null) return Report(log, CleanResult.NotFound, display);
            root.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
            return Report(log, CleanResult.Deleted, display);
        }
        catch (Exception ex)
        {
            log?.Log(LogKind.Error, $"{display} — {ex.Message}");
            return CleanResult.Failed;
        }
    }

    public static string RegistryDisplay(RegistryHive hive, RegistryView view, string subKey)
    {
        var h = hive switch
        {
            RegistryHive.LocalMachine => "HKLM",
            RegistryHive.CurrentUser => "HKCU",
            RegistryHive.ClassesRoot => "HKCR",
            RegistryHive.Users => "HKU",
            _ => hive.ToString(),
        };
        var v = view == RegistryView.Registry32 && hive == RegistryHive.LocalMachine ? L.T(" (32-бит)") : "";
        return $"{h}\\{subKey}{v}";
    }

    private static CleanResult Report(IOperationLog? log, CleanResult result, string path)
    {
        switch (result)
        {
            case CleanResult.Deleted: log?.Log(LogKind.Success, L.F("Удалено: {0}", path)); AppLog.Info("file.delete", L.F("Удалено: {0}", path)); break;
            case CleanResult.ScheduledOnReboot: log?.Log(LogKind.Warning, L.F("Будет удалено после перезагрузки: {0}", path)); break;
            case CleanResult.Protected: log?.Log(LogKind.Warning, L.F("Пропущено (системная папка): {0}", path)); break;
            case CleanResult.Failed: log?.Log(LogKind.Error, L.F("Не удалось удалить: {0}", path)); AppLog.Warn("file.delete.failed", L.F("Не удалось удалить: {0}", path)); break;
        }
        return result;
    }

    private static void ClearAttributes(string dir)
    {
        foreach (var f in SafeEnumerate(dir, files: true))
        {
            try
            {
                var a = File.GetAttributes(f);
                if ((a & (FileAttributes.ReadOnly | FileAttributes.System | FileAttributes.Hidden)) != 0)
                    File.SetAttributes(f, FileAttributes.Normal);
            }
            catch { /* продолжаем */ }
        }
    }

    private static IEnumerable<string> SafeEnumerate(string dir, bool files)
    {
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        try { return files ? Directory.EnumerateFiles(dir, "*", opts).ToList() : Directory.EnumerateDirectories(dir, "*", opts).ToList(); }
        catch { return []; }
    }

    /// <summary>Размер папки в байтах (недоступные файлы пропускаются).</summary>
    public static long DirectorySize(string dir, CancellationToken ct = default)
    {
        long total = 0;
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        try
        {
            foreach (var fi in new DirectoryInfo(dir).EnumerateFiles("*", opts))
            {
                ct.ThrowIfCancellationRequested();
                total += fi.Length;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { /* частичный результат */ }
        return total;
    }
}

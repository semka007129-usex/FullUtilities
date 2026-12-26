using System.IO;
using FullUtilities.Core;

namespace FullUtilities.Services.Security;

public interface IScanReporter
{
    /// <summary>Что проверяется сейчас (папка или область системы).</summary>
    void Current(string text);
    void Progress(int done, int total);
    void Log(LogKind kind, string text);
}

/// <param name="Path">Путь для проверки; null — системные области (память, автозагрузка).</param>
public sealed record ScanTarget(string? Path, string Label);

public sealed record ScanSummary(bool Cancelled, bool EngineUnavailable, int Checked, int Failed, int WithThreats);

/// <summary>
/// Проверка компьютера по частям: список целей (папок) проверяется по очереди движком
/// Microsoft Defender, поэтому видно, какая папка проверяется сейчас.
/// </summary>
public static class ScanEngine
{
    // Большие папки делим на подпапки, чтобы показывать ход проверки подробнее
    private static readonly HashSet<string> SplitDirs = new(StringComparer.OrdinalIgnoreCase)
        { "Users", "Program Files", "Program Files (x86)", "ProgramData", "Windows" };

    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
        { "System Volume Information", "$WinREAgent" };

    public static List<ScanTarget> Plan(ScanKind kind, string? path)
    {
        var targets = new List<ScanTarget>();
        switch (kind)
        {
            case ScanKind.Quick:
                targets.Add(new ScanTarget(null, L.T("Память, автозагрузка и системные области Windows")));
                var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                foreach (var dir in new[]
                         {
                             ShellHelper.DownloadsFolder,
                             Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                             Path.GetTempPath(),
                             Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                             Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
                             Path.Combine(profile, "AppData", "Local", "Temp"),
                         }.Where(d => !string.IsNullOrEmpty(d)).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (Directory.Exists(dir)) targets.Add(new ScanTarget(dir, dir));
                }
                break;

            case ScanKind.Full:
                targets.Add(new ScanTarget(null, L.T("Память, автозагрузка и системные области Windows")));
                foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
                    AddFolder(targets, drive.RootDirectory.FullName, split: true, depth: 0);
                break;

            default:
                if (File.Exists(path)) targets.Add(new ScanTarget(path, path));
                else if (Directory.Exists(path)) AddFolder(targets, path!, split: true, depth: 0);
                break;
        }
        return targets;
    }

    /// <summary>Добавляет папку: целиком или по подпапкам (+ файлы, лежащие прямо в ней).</summary>
    private static void AddFolder(List<ScanTarget> targets, string dir, bool split, int depth)
    {
        if (!split)
        {
            targets.Add(new ScanTarget(dir, dir));
            return;
        }

        string[] subdirs, files;
        try
        {
            var opts = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            subdirs = Directory.GetDirectories(dir, "*", opts);
            files = Directory.GetFiles(dir, "*", opts);
        }
        catch
        {
            targets.Add(new ScanTarget(dir, dir));
            return;
        }

        // Если в папке слишком много отдельных файлов — проверяем её целиком
        if (files.Length > 150)
        {
            targets.Add(new ScanTarget(dir, dir));
            return;
        }

        foreach (var f in files) targets.Add(new ScanTarget(f, f));
        foreach (var sub in subdirs)
        {
            var name = Path.GetFileName(sub);
            if (SkipDirs.Contains(name)) continue;
            AddFolder(targets, sub, split: depth == 0 && SplitDirs.Contains(name), depth + 1);
        }
    }

    public static async Task<ScanSummary> RunAsync(ScanKind kind, string? path, IScanReporter rep, CancellationToken ct)
    {
        rep.Current(L.T("Подготовка списка папок…"));
        var targets = await Task.Run(() => Plan(kind, path));
        rep.Log(LogKind.Info, L.F("Движок проверки: Microsoft Defender · объектов к проверке: {0}", targets.Count));

        int done = 0, failed = 0, threats = 0;
        var engineUnavailable = false;
        foreach (var t in targets)
        {
            if (ct.IsCancellationRequested) break;
            rep.Current(t.Label);
            rep.Progress(done, targets.Count);

            var outcome = t.Path is null
                ? await DefenderService.ScanSystemAreasAsync(ct)
                : await DefenderService.ScanPathAsync(t.Path, ct);
            done++;

            switch (outcome.Result)
            {
                case ScanResult.Threats:
                    threats++;
                    rep.Log(LogKind.Error, L.F("Обнаружена угроза: {0}", t.Label));
                    break;
                case ScanResult.Failed:
                    failed++;
                    if (outcome.HResult?.Equals("0x800106ba", StringComparison.OrdinalIgnoreCase) == true || outcome.Reason?.Contains(L.T("отключён")) == true)
                    {
                        engineUnavailable = true;
                        rep.Log(LogKind.Error, L.T("Защитник Windows отключён — проверка невозможна (например, работает другой антивирус)"));
                    }
                    else if (failed <= 15)
                        rep.Log(LogKind.Warning, L.F("Не удалось проверить: {0} ({1})", t.Label, outcome.Reason));
                    break;
                case ScanResult.Cancelled:
                    break;
            }
            if (engineUnavailable) break;
        }
        rep.Progress(done, targets.Count);

        if (kind == ScanKind.Full && !ct.IsCancellationRequested && !engineUnavailable)
        {
            rep.Current(L.T("Автозагрузка в реестре"));
            var autoruns = await Task.Run(AutorunChecker.Check, ct);
            rep.Log(autoruns.Count == 0 ? LogKind.Success : LogKind.Warning,
                autoruns.Count == 0 ? L.T("Автозагрузка: замечаний нет") : L.F("Автозагрузка: замечаний — {0}", autoruns.Count));
        }
        if (failed > 15) rep.Log(LogKind.Warning, L.F("Всего не удалось проверить объектов: {0} (обычно это системные файлы без доступа)", failed));

        return new ScanSummary(ct.IsCancellationRequested, engineUnavailable, done, failed, threats);
    }
}

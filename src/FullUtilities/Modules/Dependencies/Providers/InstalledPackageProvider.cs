using System.Text.RegularExpressions;
using FullUtilities.Core;
using FullUtilities.Services;

namespace FullUtilities.Modules.Dependencies.Providers;

/// <summary>
/// Зависимости, установленные обычным установщиком Windows и найденные по названию
/// в реестре (Java/JDK, Visual C++ Redistributable, Node.js, Python Launcher …).
/// </summary>
public sealed class InstalledPackageProvider(string category, int order, Regex pattern, string? warning = null) : IDependencyProvider
{
    public Task<IReadOnlyList<DependencyItem>> ScanAsync(CancellationToken ct) => Task.Run<IReadOnlyList<DependencyItem>>(() =>
        UninstallRegistry.ReadAll()
            .Where(e => UninstallRegistry.IsUserVisibleApp(e) && pattern.IsMatch(e.DisplayName))
            .GroupBy(e => (e.DisplayName, e.DisplayVersion))
            .Select(g => g.First())
            .Select(e => new DependencyItem
            {
                Name = e.DisplayName,
                Version = e.DisplayVersion,
                Category = category,
                Order = order,
                FolderPath = e.ResolveInstallDir(),
                Warning = warning,
                Provider = this,
                Tag = e,
            })
            .ToList(), ct);

    public async Task<bool> RemoveAsync(DependencyItem item, IOperationLog log, CancellationToken ct)
    {
        var e = (UninstallEntry)item.Tag!;
        var dir = Modules.Apps.LeftoverScanner.GuessInstallDir(e);
        log.SetStatus(L.F("Удаление: {0}", e.DisplayName));
        await UninstallerLauncher.RunAsync(e, preferSilent: true, log, ct);
        await Task.Delay(500, ct);

        var keyLeft = e.StillExists();
        if (keyLeft)
        {
            log.Log(LogKind.Warning, L.T("Деинсталлятор не удалил запись — принудительная очистка"));
            Cleaner.DeleteRegistryKey(e.Hive, e.View, e.SubKeyPath, log);
        }
        if (dir is not null && System.IO.Directory.Exists(dir))
            await Task.Run(() => Cleaner.DeleteDirectory(dir, log), ct);

        var gone = !e.StillExists() && (dir is null || !System.IO.Directory.Exists(dir));
        if (gone) log.Log(LogKind.Success, L.F("{0} удалён", e.DisplayName));
        return gone;
    }
}

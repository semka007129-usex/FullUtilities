using System.IO;
using FullUtilities.Core;
using FullUtilities.Services;

namespace FullUtilities.Modules.Dependencies.Providers;

/// <summary>Пакеты NuGet (C#) в глобальной папке пакетов (%UserProfile%\.nuget\packages).</summary>
public sealed class NuGetProvider : IDependencyProvider
{
    private static string Root =>
        Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

    public Task<IReadOnlyList<DependencyItem>> ScanAsync(CancellationToken ct) => Task.Run<IReadOnlyList<DependencyItem>>(() =>
    {
        var root = Root;
        if (!Directory.Exists(root)) return [];
        var items = new List<DependencyItem>();
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            ct.ThrowIfCancellationRequested();
            string[] versions;
            try { versions = Directory.GetDirectories(dir).Select(Path.GetFileName).OfType<string>().ToArray(); }
            catch { continue; }
            items.Add(new DependencyItem
            {
                Name = Path.GetFileName(dir),
                Version = versions.Length <= 3 ? string.Join(", ", versions) : $"{string.Join(", ", versions.Take(3))} (+{versions.Length - 3})",
                Category = L.T("C# — пакеты NuGet"),
                Order = 22,
                FolderPath = dir,
                Warning = L.T("Пакет будет удалён из глобальной папки NuGet. Проекты, которые его используют, скачают его заново при сборке."),
                Provider = this,
                Tag = dir,
            });
        }
        return items;
    }, ct);

    public Task<bool> RemoveAsync(DependencyItem item, IOperationLog log, CancellationToken ct) => Task.Run(() =>
    {
        var dir = (string)item.Tag!;
        log.SetStatus(L.F("Удаление пакета {0}…", item.Name));
        Cleaner.DeleteDirectory(dir, log);
        return !Directory.Exists(dir);
    }, ct);
}

using System.IO;
using System.Text.Json;
using FullUtilities.Core;
using FullUtilities.Services;

namespace FullUtilities.Modules.Dependencies.Providers;

/// <summary>Глобальные пакеты Node.js (npm -g).</summary>
public sealed class NpmProvider : IDependencyProvider
{
    private static Task<ProcessResult?> Npm(CancellationToken ct, params string[] args) =>
        ProcessRunner.CaptureAsync("cmd.exe", ["/d", "/c", "npm", .. args], TimeSpan.FromMinutes(3), ct);

    public async Task<IReadOnlyList<DependencyItem>> ScanAsync(CancellationToken ct)
    {
        if (ProcessRunner.FindInPath("npm.cmd") is null) return [];

        var rootRes = await Npm(ct, "root", "-g");
        var root = rootRes?.Output.Trim().Split('\n').LastOrDefault()?.Trim();
        var list = await Npm(ct, "ls", "-g", "--json", "--depth=0");
        if (list is null || string.IsNullOrWhiteSpace(list.Output)) return [];

        var items = new List<DependencyItem>();
        using var doc = JsonDocument.Parse(list.Output);
        if (!doc.RootElement.TryGetProperty("dependencies", out var deps)) return [];
        foreach (var dep in deps.EnumerateObject())
        {
            var version = dep.Value.TryGetProperty("version", out var v) ? v.GetString() : null;
            items.Add(new DependencyItem
            {
                Name = dep.Name,
                Version = version,
                Category = L.T("Node.js — глобальные пакеты npm"),
                Order = 31,
                FolderPath = root is null ? null : Path.Combine(root, dep.Name.Replace('/', '\\')),
                Warning = dep.Name == "npm" ? L.T("Без npm нельзя будет устанавливать пакеты Node.js.") : null,
                Provider = this,
                Tag = dep.Name,
            });
        }
        return items;
    }

    public async Task<bool> RemoveAsync(DependencyItem item, IOperationLog log, CancellationToken ct)
    {
        var name = (string)item.Tag!;
        log.SetStatus($"npm uninstall -g {name}…");
        log.Log(LogKind.Info, $"npm uninstall -g {name}");
        var r = await Npm(ct, "uninstall", "-g", name);
        if (r is not null)
            foreach (var line in (r.Output + "\n" + r.Error).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(5))
                log.Log(LogKind.Info, line);

        if (item.FolderPath is not null && Directory.Exists(item.FolderPath))
            await Task.Run(() => Cleaner.DeleteDirectory(item.FolderPath, log), ct);

        var gone = item.FolderPath is null ? r?.ExitCode == 0 : !Directory.Exists(item.FolderPath);
        if (gone) log.Log(LogKind.Success, L.F("Пакет {0} удалён", name));
        return gone;
    }
}

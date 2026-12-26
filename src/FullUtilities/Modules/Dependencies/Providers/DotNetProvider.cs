using System.IO;
using System.Text.RegularExpressions;
using FullUtilities.Core;
using FullUtilities.Services;

namespace FullUtilities.Modules.Dependencies.Providers;

/// <summary>.NET SDK и среды выполнения (dotnet --list-sdks / --list-runtimes).</summary>
public sealed class DotNetProvider : IDependencyProvider
{
    private sealed record DotNetInfo(string Kind, string Version, string Folder, bool X86);

    private static readonly Regex SdkLine = new(@"^(\S+)\s+\[(.+)\]\s*$", RegexOptions.Multiline);
    private static readonly Regex RuntimeLine = new(@"^(\S+)\s+(\S+)\s+\[(.+)\]\s*$", RegexOptions.Multiline);

    public async Task<IReadOnlyList<DependencyItem>> ScanAsync(CancellationToken ct)
    {
        var items = new List<DependencyItem>();
        var roots = new List<(string Exe, bool X86)>();
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (File.Exists(Path.Combine(pf, "dotnet", "dotnet.exe"))) roots.Add((Path.Combine(pf, "dotnet", "dotnet.exe"), false));
        else if (ProcessRunner.FindInPath("dotnet.exe") is { } d) roots.Add((d, false));
        if (File.Exists(Path.Combine(pf86, "dotnet", "dotnet.exe"))) roots.Add((Path.Combine(pf86, "dotnet", "dotnet.exe"), true));

        var current = Environment.Version.ToString();
        foreach (var (exe, x86) in roots)
        {
            var arch = x86 ? " (x86)" : "";
            var sdks = await ProcessRunner.CaptureAsync(exe, ["--list-sdks"], TimeSpan.FromSeconds(30), ct);
            if (sdks is not null)
                foreach (Match m in SdkLine.Matches(sdks.Output))
                {
                    var v = m.Groups[1].Value;
                    items.Add(new DependencyItem
                    {
                        Name = ".NET SDK" + arch,
                        Version = v,
                        Category = ".NET (C#) — SDK",
                        Order = 20,
                        FolderPath = Path.Combine(m.Groups[2].Value.Trim(), v),
                        Provider = this,
                        Tag = new DotNetInfo("SDK", v, Path.Combine(m.Groups[2].Value.Trim(), v), x86),
                    });
                }

            var rts = await ProcessRunner.CaptureAsync(exe, ["--list-runtimes"], TimeSpan.FromSeconds(30), ct);
            if (rts is not null)
                foreach (Match m in RuntimeLine.Matches(rts.Output))
                {
                    var kind = m.Groups[1].Value;
                    var v = m.Groups[2].Value;
                    var folder = Path.Combine(m.Groups[3].Value.Trim(), v);
                    var usedBySelf = !x86 && v == current && kind is "Microsoft.NETCore.App" or "Microsoft.WindowsDesktop.App";
                    items.Add(new DependencyItem
                    {
                        Name = FriendlyRuntime(kind) + arch,
                        Version = v,
                        Category = L.T(".NET (C#) — среды выполнения"),
                        Order = 21,
                        FolderPath = folder,
                        Warning = usedBySelf
                            ? L.T("Эту среду выполнения использует сама программа FullUtilities — после удаления она может перестать запускаться.")
                            : L.T("Программы, собранные под эту версию .NET, могут перестать запускаться."),
                        Provider = this,
                        Tag = new DotNetInfo(kind, v, folder, x86),
                    });
                }
        }
        return items;
    }

    private static string FriendlyRuntime(string kind) => kind switch
    {
        "Microsoft.NETCore.App" => ".NET Runtime",
        "Microsoft.WindowsDesktop.App" => ".NET Desktop Runtime",
        "Microsoft.AspNetCore.App" => "ASP.NET Core Runtime",
        _ => kind,
    };

    public async Task<bool> RemoveAsync(DependencyItem item, IOperationLog log, CancellationToken ct)
    {
        if (item.Tag is not DotNetInfo info) return false;
        var ver = new Regex($@"(?<![\d.]){Regex.Escape(info.Version)}(?![\d])");
        var arch = info.X86 ? "x86" : "x64";

        bool Matches(UninstallEntry e)
        {
            var n = e.DisplayName;
            if (!ver.IsMatch(n)) return false;
            if (n.Contains("(x86)") && !info.X86 || n.Contains("(x64)") && info.X86) return false;
            if (n.Contains("(arm64)", StringComparison.OrdinalIgnoreCase)) return false;
            return info.Kind switch
            {
                "SDK" => n.Contains(".NET", StringComparison.OrdinalIgnoreCase) && n.Contains("SDK"),
                "Microsoft.NETCore.App" => Regex.IsMatch(n, @"\.NET( Core)? Runtime|\.NET Host", RegexOptions.IgnoreCase) && !n.Contains("Desktop"),
                "Microsoft.WindowsDesktop.App" => n.Contains("Desktop Runtime", StringComparison.OrdinalIgnoreCase),
                "Microsoft.AspNetCore.App" => n.Contains("ASP.NET Core", StringComparison.OrdinalIgnoreCase),
                _ => false,
            };
        }

        var all = UninstallRegistry.ReadAll().Where(Matches).ToList();
        // Сначала пакеты-«бандлы» (видимые в «Программах»), затем отдельные MSI
        var targets = all.Where(e => !e.IsSystemComponent).ToList();
        if (targets.Count == 0) targets = all;

        log.Log(LogKind.Info, L.F("Найдено записей установщика: {0} ({1})", targets.Count, arch));
        foreach (var e in targets)
        {
            ct.ThrowIfCancellationRequested();
            log.SetStatus(L.F("Удаление: {0}", e.DisplayName));
            log.Log(LogKind.Info, e.DisplayName);
            await UninstallerLauncher.RunAsync(e, preferSilent: true, log, ct);
        }

        if (Directory.Exists(info.Folder))
        {
            log.Log(LogKind.Info, L.T("Удаление оставшейся папки"));
            await Task.Run(() => Cleaner.DeleteDirectory(info.Folder, log), ct);
        }

        var gone = !Directory.Exists(info.Folder);
        if (gone) log.Log(LogKind.Success, L.F("{0} {1} удалён", item.Name, info.Version));
        return gone;
    }
}

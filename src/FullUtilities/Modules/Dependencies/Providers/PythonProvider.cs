using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using FullUtilities.Core;
using FullUtilities.Services;
using Microsoft.Win32;

namespace FullUtilities.Modules.Dependencies.Providers;

/// <summary>Интерпретаторы Python и установленные в них пакеты (pip).</summary>
public sealed class PythonProvider : IDependencyProvider
{
    private sealed record Interpreter(string Exe, string? Company, string? Tag, RegistryHive? Hive, RegistryView? View);
    private sealed record InterpreterInfo(Interpreter Source, string Version, string Exe, string Prefix);
    private sealed record PackageInfo(string Exe, string Name, string? DistPath);

    // Скрипт выполняется внутри каждого интерпретатора и возвращает JSON со списком пакетов.
    private const string Probe = """
import json, sys, sysconfig
from importlib import metadata
pk = []
for d in metadata.distributions():
    try:
        n = d.metadata['Name']
    except Exception:
        n = None
    if not n:
        continue
    p = getattr(d, '_path', None)
    pk.append([n, d.version, str(p) if p else ''])
print(json.dumps({'v': sys.version.split()[0], 'exe': sys.executable, 'prefix': sys.base_prefix, 'pkgs': pk}))
""";

    public async Task<IReadOnlyList<DependencyItem>> ScanAsync(CancellationToken ct)
    {
        var items = new List<DependencyItem>();
        var seenExe = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var interp in await FindInterpretersAsync(ct))
        {
            var r = await ProcessRunner.CaptureAsync(interp.Exe, ["-I", "-c", Probe], TimeSpan.FromSeconds(60), ct);
            if (r is null || r.ExitCode != 0) continue;
            using var doc = JsonDocument.Parse(r.Output.Trim().Split('\n').Last());
            var root = doc.RootElement;
            var version = root.GetProperty("v").GetString() ?? "?";
            var exe = root.GetProperty("exe").GetString() ?? interp.Exe;
            var prefix = root.GetProperty("prefix").GetString() ?? Path.GetDirectoryName(exe)!;
            if (!seenExe.Add(PathSafety.Normalize(exe))) continue;

            var info = new InterpreterInfo(interp, version, exe, prefix);
            items.Add(new DependencyItem
            {
                Name = $"Python {version}",
                Version = version,
                Category = L.T("Python — интерпретаторы"),
                Order = 10,
                FolderPath = prefix,
                Warning = L.T("Будут удалены интерпретатор Python и все установленные в него пакеты."),
                Provider = this,
                Tag = info,
            });

            var shortVer = string.Join('.', version.Split('.').Take(2));
            foreach (var p in root.GetProperty("pkgs").EnumerateArray())
            {
                var name = p[0].GetString();
                if (string.IsNullOrWhiteSpace(name)) continue;
                var dist = p[2].GetString();
                items.Add(new DependencyItem
                {
                    Name = name,
                    Version = p[1].GetString(),
                    Category = L.F("Python {0} — пакеты", shortVer),
                    Order = 11,
                    FolderPath = string.IsNullOrEmpty(dist) ? prefix : dist,
                    Warning = name.Equals("pip", StringComparison.OrdinalIgnoreCase)
                        ? L.T("Без pip нельзя будет устанавливать и удалять пакеты Python.") : null,
                    Provider = this,
                    Tag = new PackageInfo(exe, name, string.IsNullOrEmpty(dist) ? null : dist),
                });
            }
        }
        return items;
    }

    public Task<bool> RemoveAsync(DependencyItem item, IOperationLog log, CancellationToken ct) => item.Tag switch
    {
        PackageInfo p => RemovePackageAsync(p, log, ct),
        InterpreterInfo i => RemoveInterpreterAsync(i, log, ct),
        _ => Task.FromResult(false),
    };

    // ---------------- Пакеты ----------------

    private static async Task<bool> RemovePackageAsync(PackageInfo p, IOperationLog log, CancellationToken ct)
    {
        log.SetStatus($"pip uninstall {p.Name}…");
        log.Log(LogKind.Info, $"{p.Exe} -m pip uninstall -y {p.Name}");
        var r = await ProcessRunner.CaptureAsync(p.Exe, ["-m", "pip", "uninstall", "-y", "--disable-pip-version-check", p.Name],
            TimeSpan.FromMinutes(5), ct);
        if (r is not null)
            foreach (var line in (r.Output + "\n" + r.Error).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(6))
                log.Log(r.ExitCode == 0 ? LogKind.Info : LogKind.Warning, line);

        // Если pip не справился — удаляем вручную по файлу RECORD
        if (p.DistPath is not null && (Directory.Exists(p.DistPath) || File.Exists(p.DistPath)))
        {
            log.Log(LogKind.Warning, L.T("pip не удалил пакет — ручное удаление по списку файлов RECORD"));
            await Task.Run(() => RemoveByRecord(p.DistPath, log), ct);
        }

        var gone = p.DistPath is null ? r?.ExitCode == 0 : !Directory.Exists(p.DistPath) && !File.Exists(p.DistPath);
        if (gone) log.Log(LogKind.Success, L.F("Пакет {0} удалён", p.Name));
        return gone;
    }

    private static void RemoveByRecord(string distPath, IOperationLog log)
    {
        var site = Path.GetDirectoryName(distPath)!;
        var record = Path.Combine(distPath, "RECORD");
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(record))
        {
            foreach (var line in File.ReadAllLines(record))
            {
                var rel = line.Split(',')[0].Trim();
                if (rel.Length == 0) continue;
                var full = Path.GetFullPath(Path.Combine(site, rel));
                // Не выходим за пределы окружения Python
                var envRoot = Path.GetFullPath(Path.Combine(site, "..", ".."));
                if (!PathSafety.IsSameOrInside(full, envRoot)) continue;
                if (File.Exists(full)) Cleaner.DeleteFile(full, log);
                var d = Path.GetDirectoryName(full);
                if (d is not null) dirs.Add(d);
            }
        }
        foreach (var d in dirs.OrderByDescending(d => d.Length))
        {
            try
            {
                if (Directory.Exists(d) && !d.Equals(site, StringComparison.OrdinalIgnoreCase))
                {
                    var cache = Path.Combine(d, "__pycache__");
                    if (Directory.Exists(cache)) Directory.Delete(cache, true);
                    if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
                }
            }
            catch { }
        }
        if (Directory.Exists(distPath)) Cleaner.DeleteDirectory(distPath, log);
        else if (File.Exists(distPath)) Cleaner.DeleteFile(distPath, log);
    }

    // ---------------- Интерпретаторы ----------------

    private static async Task<bool> RemoveInterpreterAsync(InterpreterInfo i, IOperationLog log, CancellationToken ct)
    {
        log.SetStatus(L.F("Удаление Python {0}…", i.Version));

        // 1. Установщик python.org (запись в «Программах и компонентах»)
        var entries = UninstallRegistry.ReadAll()
            .Where(e => Regex.IsMatch(e.DisplayName, $@"^Python {Regex.Escape(i.Version)}\b") && !e.IsSystemComponent)
            .ToList();
        foreach (var e in entries)
        {
            log.Log(LogKind.Info, L.F("Запуск деинсталлятора: {0}", e.DisplayName));
            await UninstallerLauncher.RunAsync(e, preferSilent: true, log, ct);
        }

        // 2. Python install manager (py uninstall)
        if (entries.Count == 0 && i.Source.Tag is not null && ProcessRunner.FindInPath("py.exe") is { } py)
        {
            var tag = $"{i.Source.Company ?? "PythonCore"}\\{i.Source.Tag}";
            log.Log(LogKind.Info, $"py uninstall -y {tag}");
            var r = await ProcessRunner.CaptureAsync(py, ["uninstall", "-y", tag], TimeSpan.FromMinutes(5), ct);
            if (r is not null)
                foreach (var line in (r.Output + "\n" + r.Error).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(5))
                    log.Log(LogKind.Info, line);
        }

        // 3. Остатки: папка интерпретатора, пользовательские пакеты, запись PEP 514
        await Task.Run(() =>
        {
            if (Directory.Exists(i.Prefix)) Cleaner.DeleteDirectory(i.Prefix, log);

            var parts = i.Version.Split('.');
            if (parts.Length >= 2)
            {
                var userSite = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Python", $"Python{parts[0]}{parts[1]}");
                if (Directory.Exists(userSite)) Cleaner.DeleteDirectory(userSite, log);
            }

            if (i.Source is { Hive: { } hive, View: { } view, Tag: { } t })
                Cleaner.DeleteRegistryKey(hive, view, $@"Software\Python\{i.Source.Company ?? "PythonCore"}\{t}", log);
        }, ct);

        var gone = !File.Exists(i.Exe);
        if (gone) log.Log(LogKind.Success, L.F("Python {0} удалён", i.Version));
        return gone;
    }

    private static async Task<List<Interpreter>> FindInterpretersAsync(CancellationToken ct)
    {
        var list = new List<Interpreter>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(Interpreter i)
        {
            try
            {
                var full = PathSafety.Normalize(i.Exe);
                if (!File.Exists(full) || full.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) return;
                if (seen.Add(full)) list.Add(i with { Exe = full });
            }
            catch { }
        }

        // PEP 514: HKCU/HKLM\Software\Python\<Company>\<Tag>\InstallPath
        foreach (var (hive, view) in new[] { (RegistryHive.CurrentUser, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32) })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var py = root.OpenSubKey(@"Software\Python");
                if (py is null) continue;
                foreach (var company in py.GetSubKeyNames().Where(c => !c.Equals("PyLauncher", StringComparison.OrdinalIgnoreCase)))
                {
                    using var ck = py.OpenSubKey(company);
                    if (ck is null) continue;
                    foreach (var tag in ck.GetSubKeyNames())
                    {
                        using var ip = ck.OpenSubKey(tag + @"\InstallPath");
                        if (ip is null) continue;
                        var exe = ip.GetValue("ExecutablePath") as string;
                        if (string.IsNullOrWhiteSpace(exe) && ip.GetValue(null) is string dir)
                            exe = Path.Combine(dir, "python.exe");
                        if (!string.IsNullOrWhiteSpace(exe)) Add(new Interpreter(exe, company, tag, hive, view));
                    }
                }
            }
            catch { }
        }

        // py -0p (лаунчер)
        if (ProcessRunner.FindInPath("py.exe") is { } launcher)
        {
            var r = await ProcessRunner.CaptureAsync(launcher, ["-0p"], TimeSpan.FromSeconds(20), ct);
            if (r is not null)
                foreach (Match m in Regex.Matches(r.Output, @"-V:(\S+?)(\[\S*\])?\s+\*?\s*([A-Za-z]:\\.+?python[w]?\.exe)", RegexOptions.IgnoreCase))
                {
                    var tag = m.Groups[1].Value;
                    string? company = tag.Contains('\\') ? tag[..tag.IndexOf('\\')] : null;
                    if (company is not null) tag = tag[(tag.IndexOf('\\') + 1)..];
                    Add(new Interpreter(m.Groups[3].Value.Trim(), company, tag, null, null));
                }
        }

        // python.exe в PATH
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try { Add(new Interpreter(Path.Combine(dir, "python.exe"), null, null, null, null)); } catch { }
        }
        return list;
    }
}

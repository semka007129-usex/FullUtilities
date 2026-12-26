using System.Diagnostics;
using System.IO;
using FullUtilities.Core;

namespace FullUtilities.Services.Security;

public enum ScanKind { Quick, Full, Custom }

public enum ScanResult { Clean, Threats, Failed, Cancelled }

public sealed record ScanOutcome(ScanResult Result, string? HResult, string? Reason);

public sealed record DefenderStatus(
    bool Available, bool RealTimeProtection, bool AntivirusEnabled, DateTime? SignaturesUpdated,
    string? SignatureVersion, DateTime? LastQuickScan, DateTime? LastFullScan, string? Mode);

/// <summary>
/// Работа с Защитником Windows: состояние защиты, журнал угроз и запуск проверок
/// движком Microsoft Defender (MpCmdRun.exe).
/// </summary>
public static class DefenderService
{
    public static async Task<DefenderStatus> GetStatusAsync()
    {
        const string script = """
            $s = Get-MpComputerStatus
            if (-not $s) { return }
            function D($d) { if ($d) { $d.ToString('o') } else { $null } }
            [pscustomobject]@{
              rtp = [bool]$s.RealTimeProtectionEnabled; av = [bool]$s.AntivirusEnabled
              sig = D $s.AntivirusSignatureLastUpdated; sigVer = $s.AntivirusSignatureVersion
              quick = D $s.QuickScanEndTime; full = D $s.FullScanEndTime; mode = [string]$s.AMRunningMode
            } | ConvertTo-Json -Compress
            """;
        var j = await PowerShellRunner.RunJsonAsync(script);
        if (j is not { } e) return new DefenderStatus(false, false, false, null, null, null, null, null);
        return new DefenderStatus(true, e.Bool("rtp") == true, e.Bool("av") == true, e.Date("sig"), e.Str("sigVer"),
            e.Date("quick"), e.Date("full"), e.Str("mode"));
    }

    /// <summary>Все угрозы из журнала Защитника.</summary>
    public static async Task<List<ThreatItem>> GetThreatsAsync()
    {
        const string script = """
            $t = @{}; Get-MpThreat | ForEach-Object { $t[[string]$_.ThreatID] = $_ }
            $list = @(Get-MpThreatDetection | ForEach-Object {
              $th = $t[[string]$_.ThreatID]
              [pscustomobject]@{
                id = [string]$_.ThreatID; name = [string]$th.ThreatName; sev = [int]$th.SeverityID; cat = [int]$th.CategoryID
                active = [bool]$th.IsActive; status = [int]$_.ThreatStatusID; proc = [string]$_.ProcessName
                res = @($_.Resources); time = if ($_.InitialDetectionTime) { $_.InitialDetectionTime.ToString('o') } else { $null }
              }
            })
            ConvertTo-Json -InputObject $list -Depth 4 -Compress
            """;
        var result = new List<ThreatItem>();
        foreach (var e in (await PowerShellRunner.RunJsonAsync(script)).AsArray())
        {
            var resources = e.TryGetProperty("res", out var r) && r.ValueKind == System.Text.Json.JsonValueKind.Array
                ? r.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : [];
            var file = resources.Select(ParseResource).FirstOrDefault(p => p is not null);
            var web = resources.FirstOrDefault(x => x.StartsWith("webfile:", StringComparison.OrdinalIgnoreCase));
            var proc = e.Str("proc");
            var source = !string.IsNullOrWhiteSpace(proc) && proc != "Unknown" ? proc
                : web is not null ? L.T("Загрузка из интернета (браузер)") : L.T("Файловая система");
            var status = e.Int("status");
            var exists = file is not null && File.Exists(file);
            var active = e.Bool("active") == true || status is 1 or 102 or 103 or 105 or 107 || (exists && status is not (5 or 6));
            var name = e.Str("name") ?? L.T("Неизвестная угроза");

            result.Add(new ThreatItem
            {
                Id = $"def:{e.Str("id")}:{file}",
                Name = name,
                TypeName = ThreatTypes.FromName(name, e.Int("cat")),
                Severity = MapSeverity(e.Int("sev")),
                Origin = ThreatOrigin.Defender,
                FilePath = file,
                Source = source,
                DetectedAt = e.Date("time"),
                IsActive = active,
                StatusText = active ? L.T("Требует действия") : StatusName(status),
            });
        }
        return result;
    }

    private static string? ParseResource(string r)
    {
        // «file:_C:\path», «webfile:_C:\path|url|…», «containerfile:_C:\a.zip», «process:_pid:…»
        var idx = r.IndexOf(":_", StringComparison.Ordinal);
        if (idx < 0) return null;
        var kind = r[..idx];
        if (kind is not ("file" or "webfile" or "containerfile")) return null;
        var path = r[(idx + 2)..].Split('|')[0];
        return path.Length > 2 && path[1] == ':' ? path : null;
    }

    private static ThreatSeverity MapSeverity(int id) => id switch
    {
        5 => ThreatSeverity.Critical,
        4 => ThreatSeverity.High,
        2 => ThreatSeverity.Medium,
        1 => ThreatSeverity.Low,
        _ => ThreatSeverity.Medium,
    };

    private static string StatusName(int s) => s switch
    {
        2 => L.T("Вылечено Защитником Windows"),
        3 => L.T("В карантине Защитника Windows"),
        4 => L.T("Удалено Защитником Windows"),
        5 => L.T("Разрешено пользователем"),
        6 => L.T("Заблокировано Защитником Windows"),
        _ => L.T("Обезврежено"),
    };

    // ---------------- Проверка ----------------

    public static string? FindMpCmdRun()
    {
        // Новейшая платформа Defender обновляется в ProgramData, классическая копия — в Program Files
        var platform = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            @"Microsoft\Windows Defender\Platform");
        try
        {
            if (Directory.Exists(platform))
            {
                var latest = Directory.GetDirectories(platform)
                    .Select(d => Path.Combine(d, "MpCmdRun.exe")).Where(File.Exists)
                    .OrderByDescending(f => Version.TryParse(Path.GetFileName(Path.GetDirectoryName(f))?.Split('-')[0], out var v) ? v : new Version())
                    .FirstOrDefault();
                if (latest is not null) return latest;
            }
        }
        catch { }
        var classic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Windows Defender\MpCmdRun.exe");
        return File.Exists(classic) ? classic : null;
    }

    /// <summary>Проверяет один файл или папку (со всем содержимым и архивами) движком Microsoft Defender.</summary>
    public static Task<ScanOutcome> ScanPathAsync(string path, CancellationToken ct) =>
        RunScanAsync(["-Scan", "-ScanType", "3", "-File", path], ct);

    /// <summary>Быстрая проверка системных областей: память, автозагрузка, службы, ключевые папки Windows.</summary>
    public static Task<ScanOutcome> ScanSystemAreasAsync(CancellationToken ct) =>
        RunScanAsync(["-Scan", "-ScanType", "1"], ct);

    private static async Task<ScanOutcome> RunScanAsync(string[] args, CancellationToken ct)
    {
        var exe = FindMpCmdRun();
        if (exe is null) return new ScanOutcome(ScanResult.Failed, null, L.T("Движок Защитника Windows (MpCmdRun.exe) не найден"));

        ProcessResult? r;
        try { r = await ProcessRunner.CaptureAsync(exe, args, TimeSpan.FromHours(12), ct); }
        catch (OperationCanceledException) { r = null; }
        if (ct.IsCancellationRequested)
        {
            // Проверка выполняется службой Защитника — останавливаем её явно
            await ProcessRunner.CaptureAsync(exe, ["-Scan", "-Cancel"], TimeSpan.FromSeconds(30));
            return new ScanOutcome(ScanResult.Cancelled, null, null);
        }
        if (r is null) return new ScanOutcome(ScanResult.Failed, null, L.T("Не удалось запустить проверку"));

        // Код 2 означает и «найдены угрозы», и ошибку — различаем по тексту вывода
        var msg = (r.Output + " " + r.Error).Trim();
        var failed = msg.Contains("Failed with hr", StringComparison.OrdinalIgnoreCase);
        if (!failed && r.ExitCode == 0) return new ScanOutcome(ScanResult.Clean, null, null);
        if (!failed && r.ExitCode == 2) return new ScanOutcome(ScanResult.Threats, null, null);

        var hr = System.Text.RegularExpressions.Regex.Match(msg, @"0x[0-9a-fA-F]{8}").Value;
        var reason = hr.ToLowerInvariant() switch
        {
            "0x800106ba" => L.T("Защитник Windows отключён (например, работает другой антивирус)"),
            "0x80508023" => L.T("нет доступа, слишком длинный путь или объект в исключениях"),
            "0x80508019" => L.T("объект не найден"),
            _ => msg.Contains("disabled", StringComparison.OrdinalIgnoreCase) ? L.T("Защитник Windows отключён") : L.F("код {0}", r.ExitCode),
        };
        return new ScanOutcome(ScanResult.Failed, hr.Length > 0 ? hr : null, reason);
    }

    /// <summary>Открывает настройки защиты от вирусов и угроз (там включается защита в реальном времени).</summary>
    public static void OpenProtectionSettings()
    {
        try { Process.Start(new ProcessStartInfo("windowsdefender://threatsettings") { UseShellExecute = true }); }
        catch
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:windowsdefender") { UseShellExecute = true }); } catch { }
        }
    }
}

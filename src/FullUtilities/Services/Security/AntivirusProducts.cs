using System.IO;

namespace FullUtilities.Services.Security;

public sealed record AntivirusProduct(string Name, string? ExePath, bool Installed, bool Enabled, bool UpToDate, UninstallEntry? Uninstall)
{
    public string StateText => !Installed
        ? L.T("Не установлен")
        : (Enabled ? L.T("Включён") : L.T("Выключен")) + (UpToDate ? "" : L.T(" · базы устарели"));

    public string UninstallText => !Installed
        ? L.T("Программа уже удалена — в Центре безопасности Windows осталась только её регистрация")
        : Uninstall is null ? L.T("Деинсталлятор не найден") : Uninstall.DisplayName;
}

/// <summary>Антивирусы, зарегистрированные в Центре безопасности Windows (кроме Защитника Windows).</summary>
public static class AntivirusProducts
{
    public static async Task<List<AntivirusProduct>> LoadAsync()
    {
        const string script = """
            $list = @(Get-CimInstance -Namespace root/SecurityCenter2 -ClassName AntiVirusProduct |
              Select-Object @{n='name';e={$_.displayName}}, @{n='path';e={$_.pathToSignedProductExe}}, @{n='state';e={[int]$_.productState}})
            ConvertTo-Json -InputObject $list -Compress
            """;
        var json = await PowerShellRunner.RunJsonAsync(script);
        var entries = await Task.Run(() => UninstallRegistry.ReadAll().Where(UninstallRegistry.IsUserVisibleApp).ToList());
        var result = new List<AntivirusProduct>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var e in json.AsArray())
        {
            var name = e.Str("name") ?? "";
            var path = e.Str("path");
            if (name.Length == 0 || name.Contains("Windows Defender", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Microsoft Defender", StringComparison.OrdinalIgnoreCase)) continue;

            var exe = path is not null && Path.IsPathRooted(path) ? Environment.ExpandEnvironmentVariables(path) : null;
            var exeDir = exe is null ? null : Path.GetDirectoryName(exe);
            // Папки антивируса нет — после удаления осталась только регистрация в Центре безопасности
            var installed = exeDir is null || Directory.Exists(exeDir);
            var entry = installed ? FindUninstall(name, exeDir, entries) : null;
            if (!seen.Add(entry?.KeyName ?? name + exe)) continue;

            // productState: биты 12–15 — состояние движка (1 = включён), биты 4–7 — базы (0 = актуальны)
            var state = e.Int("state");
            result.Add(new AntivirusProduct(entry?.DisplayName ?? name, exe, installed,
                installed && ((state >> 12) & 0xF) == 1, ((state >> 4) & 0xF) == 0, entry));
        }
        return result.OrderByDescending(p => p.Installed).ThenBy(p => p.Name).ToList();
    }

    private static UninstallEntry? FindUninstall(string name, string? exeDir, List<UninstallEntry> entries)
    {
        // Надёжно — по папке: исполняемый файл антивируса лежит внутри папки установки
        if (exeDir is not null)
        {
            return entries
                .Select(u => (Entry: u, Dir: u.ResolveInstallDir()))
                .Where(x => x.Dir is not null && PathSafety.IsSameOrInside(PathSafety.Normalize(exeDir), x.Dir) && !PathSafety.IsProtected(x.Dir))
                .OrderByDescending(x => x.Dir!.Length)
                .Select(x => x.Entry)
                .FirstOrDefault();
        }
        // Путь неизвестен — только точное совпадение начала названия («ESET Security» → «ESET Security 17.1»)
        return entries.Where(u => u.DisplayName.StartsWith(name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(u => u.DisplayName.Length).FirstOrDefault();
    }
}

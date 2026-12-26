using System.IO;
using System.Text.RegularExpressions;
using FullUtilities.Core;

namespace FullUtilities.Services;

/// <summary>Запуск штатного деинсталлятора программы по записи из реестра.</summary>
public static class UninstallerLauncher
{
    private static readonly Regex GuidRx = new(@"\{[0-9A-Fa-f\-]{36}\}");

    /// <param name="preferSilent">true — по возможности удалять без окон (для библиотек и рантаймов).</param>
    public static async Task<int?> RunAsync(UninstallEntry entry, bool preferSilent, IOperationLog log, CancellationToken ct)
    {
        var (file, args) = BuildCommand(entry, preferSilent);
        if (file is null)
        {
            log.Log(LogKind.Warning, L.T("Деинсталлятор не указан в реестре"));
            return null;
        }

        log.Log(LogKind.Info, L.F("Деинсталлятор: {0} {1}", file, args).Trim());
        if (Path.IsPathRooted(file) && !File.Exists(file))
        {
            log.Log(LogKind.Warning, L.T("Файл деинсталлятора не найден — будет выполнена принудительная очистка"));
            return null;
        }

        try
        {
            var code = await ProcessRunner.RunAndWaitTreeAsync(file, args, ct);
            if (code is null) log.Log(LogKind.Warning, L.T("Ожидание деинсталлятора прервано"));
            else log.Log(code is 0 or 3010 or 1641 ? LogKind.Success : LogKind.Warning, L.F("Деинсталлятор завершился (код {0})", code));
            return code;
        }
        catch (Exception ex)
        {
            log.Log(LogKind.Error, L.F("Не удалось запустить деинсталлятор: {0}", ex.Message));
            return null;
        }
    }

    public static (string? File, string Args) BuildCommand(UninstallEntry e, bool preferSilent)
    {
        // Windows Installer: всегда используем msiexec /x {код продукта}
        if (e.IsMsiProduct)
        {
            var guid = Guid.TryParse(e.KeyName, out _) ? e.KeyName : GuidRx.Match(e.UninstallString ?? "").Value;
            if (!string.IsNullOrEmpty(guid))
                return ("msiexec.exe", $"/x {guid} {(preferSilent ? "/qn" : "/passive")} /norestart");
        }

        if (preferSilent && !string.IsNullOrWhiteSpace(e.QuietUninstallString))
            return Split(e.QuietUninstallString);

        if (string.IsNullOrWhiteSpace(e.UninstallString))
            return string.IsNullOrWhiteSpace(e.QuietUninstallString) ? (null, "") : Split(e.QuietUninstallString);

        var (file, args) = Split(e.UninstallString);
        if (file is not null && file.EndsWith("msiexec.exe", StringComparison.OrdinalIgnoreCase))
        {
            var guid = GuidRx.Match(args).Value;
            if (guid.Length > 0) return (file, $"/x {guid} {(preferSilent ? "/qn" : "/passive")} /norestart");
        }

        // Установщики WiX Burn (рантаймы .NET, VC++, Python): «... /uninstall» + тихий режим
        if (preferSilent && args.Contains("/uninstall", StringComparison.OrdinalIgnoreCase)
            && !args.Contains("/quiet", StringComparison.OrdinalIgnoreCase))
            args += " /quiet /norestart";

        return (file, args);
    }

    /// <summary>Разделяет командную строку на путь к файлу и аргументы.</summary>
    public static (string? File, string Args) Split(string command)
    {
        var cmd = Environment.ExpandEnvironmentVariables(command.Trim());
        if (cmd.Length == 0) return (null, "");

        if (cmd[0] == '"')
        {
            var end = cmd.IndexOf('"', 1);
            if (end > 0) return (cmd[1..end], cmd[(end + 1)..].Trim());
        }

        var exe = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0) return (cmd[..(exe + 4)], cmd[(exe + 4)..].Trim());

        var space = cmd.IndexOf(' ');
        return space < 0 ? (cmd, "") : (cmd[..space], cmd[(space + 1)..].Trim());
    }
}

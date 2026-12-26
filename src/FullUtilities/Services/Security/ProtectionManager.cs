using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace FullUtilities.Services.Security;

/// <summary>
/// Включение/выключение активной защиты: задание Планировщика Windows запускает агент
/// (FullUtilities.exe --agent) при входе в систему с правами администратора и без окна UAC.
/// </summary>
public static class ProtectionManager
{
    public const string TaskName = @"FullUtilities\ActiveProtection";
    public const string AgentMutexName = @"Local\FullUtilities.Agent";

    public static bool AgentRunning
    {
        get
        {
            if (!Mutex.TryOpenExisting(AgentMutexName, out var m)) return false;
            m.Dispose();
            return true;
        }
    }

    /// <summary>Сохраняет настройки и приводит задание и агент в соответствие с ними.</summary>
    public static async Task ApplyAsync(ProtectionSettings settings)
    {
        settings.Save();
        AppLog.Info("protection.settings", L.F("Настройки активной защиты изменены · включено функций: {0} · уведомления: {1}", settings.EnabledCount, (settings.Notifications ? L.T("вкл") : L.T("выкл"))));
        if (settings.AnyFeature)
        {
            await RegisterTaskAsync();
            if (!AgentRunning) StartAgent();
        }
        else
        {
            await DeleteTaskAsync(); // агент сам завершится, прочитав новые настройки
        }
    }

    /// <summary>При запуске программы: если защита включена, но агент не работает — запускаем.</summary>
    public static async Task EnsureAsync()
    {
        var s = ProtectionSettings.Load();
        if (!s.AnyFeature) return;
        if (!await TaskExistsAsync()) await RegisterTaskAsync();
        if (!AgentRunning) StartAgent();
    }

    public static void StartAgent()
    {
        try
        {
            Process.Start(new ProcessStartInfo(SelfManager.ExePath, "--agent") { UseShellExecute = false, CreateNoWindow = true });
        }
        catch { }
    }

    public static async Task<bool> TaskExistsAsync()
    {
        var r = await ProcessRunner.CaptureAsync("schtasks.exe", ["/Query", "/TN", TaskName], TimeSpan.FromSeconds(15));
        return r?.ExitCode == 0;
    }

    private static async Task RegisterTaskAsync()
    {
        var user = WindowsIdentity.GetCurrent().Name;
        var exe = SecurityElement.Escape(SelfManager.ExePath);
        var xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>FullUtilities — активная защита (проверка загрузок, флешек, автозагрузки и фоновая проверка ПК)</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{SecurityElement.Escape(user)}</UserId>
                  <Delay>PT20S</Delay>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{SecurityElement.Escape(user)}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>true</StartWhenAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{exe}</Command>
                  <Arguments>--agent</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;
        var file = Path.Combine(Path.GetTempPath(), $"fullutilities_task_{Guid.NewGuid():N}.xml");
        await File.WriteAllTextAsync(file, xml, Encoding.Unicode);
        try { await ProcessRunner.CaptureAsync("schtasks.exe", ["/Create", "/TN", TaskName, "/XML", file, "/F"], TimeSpan.FromSeconds(30)); }
        finally { try { File.Delete(file); } catch { } }
    }

    private static Task DeleteTaskAsync() =>
        ProcessRunner.CaptureAsync("schtasks.exe", ["/Delete", "/TN", TaskName, "/F"], TimeSpan.FromSeconds(15));

    /// <summary>Для удаления программы: убрать задание и остановить агент и фоновые проверки.</summary>
    public static void RemoveEverything()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("schtasks.exe", $"/Delete /TN \"{TaskName}\" /F")
            { UseShellExecute = false, CreateNoWindow = true });
            p?.WaitForExit(10000);
        }
        catch { }
        var self = Environment.ProcessId;
        foreach (var p in Process.GetProcessesByName("FullUtilities").Where(p => p.Id != self))
        {
            try { p.Kill(); } catch { }
        }
    }
}

using FullUtilities.Core;
using FullUtilities.Services.Security;

namespace FullUtilities.Modules.Antivirus.Dialogs;

/// <summary>
/// Выбор и выполнение проверки. Сама проверка идёт в отдельном процессе (<see cref="ScanJob"/>),
/// окно только показывает её ход — его можно скрыть, и проверка продолжится в фоне,
/// даже если закрыть программу. По окончании придёт уведомление.
/// </summary>
public static class ScanFlow
{
    public static async Task RunAsync(IAppHost host)
    {
        if (ScanJob.IsRunning(out _))
        {
            await AttachAsync(host);
            return;
        }

        var ov = host.Overlay;
        var dialog = new ScanDialog(ov);
        if (!await ov.ShowContentAsync(L.T("Проверка компьютера"), L.T("Выберите тип проверки"), dialog, 660, L.T("Отмена"), ""))
            return;

        if (!ScanJob.Start(dialog.Kind, dialog.Path))
        {
            ov.Begin(L.T("Проверка компьютера"));
            ov.Log(LogKind.Error, L.T("Не удалось запустить проверку"));
            await ov.FinishAsync(false, L.T("Ошибка запуска"));
            return;
        }
        await AttachAsync(host);
    }

    /// <summary>Показывает ход уже запущенной проверки.</summary>
    public static async Task AttachAsync(IAppHost host)
    {
        var ov = host.Overlay;
        var status = ScanJob.Read();
        if (status is null) return;

        ov.Begin(status.Title, width: 780);
        var detached = false;
        var stopping = false;
        ov.SetCancel(L.T("Остановить проверку"), () => { stopping = true; ScanJob.RequestCancel(); });
        ov.SetPrimaryAction(L.T("Продолжить в фоне"), () => { detached = true; ov.Hide(); });

        var shown = 0;
        while (true)
        {
            ScanJob.Heartbeat();
            status = ScanJob.Read() ?? status;

            for (; shown < status.Log.Count; shown++) ov.Log(status.Log[shown].Kind, status.Log[shown].Text);

            var elapsed = DateTime.Now - status.Started;
            var progress = status.Total > 0 ? L.F(" · {0} из {1}", status.Done, status.Total) : "";
            ov.SetStatus((stopping ? L.T("Остановка проверки…") : L.T("Идёт проверка движком Microsoft Defender")) +
                         L.F("{0} · прошло {1:00}:{2:00}:{3:00}", progress, (int)elapsed.TotalHours, elapsed.Minutes, elapsed.Seconds));
            ov.SetFooter(string.IsNullOrEmpty(status.Current) ? "" : L.T("Проверяется: ") + status.Current);

            if (detached)
            {
                host.SetStatus(L.T("Проверка продолжается в фоне — по окончании придёт уведомление"));
                return;
            }
            if (status.State != "running" || !ScanJob.IsRunning(out _)) break;
            await Task.Delay(500);
        }

        ThreatCenter.NotifyChanged();
        var summary = status.Summary ?? L.T("Проверка завершена");
        switch (status.State)
        {
            case "done" when status.ActiveThreats > 0:
                await ov.FinishAsync(false, summary + L.T(". Откройте «Уровень угрозы», чтобы обезвредить их."));
                break;
            case "done":
                await ov.FinishAsync(true, summary, warning: summary.Contains(L.T("обезврежены"), StringComparison.OrdinalIgnoreCase));
                break;
            case "cancelled":
                await ov.FinishAsync(true, summary, warning: true);
                break;
            case "running":
                await ov.FinishAsync(false, L.T("Процесс проверки неожиданно завершился"));
                break;
            default:
                await ov.FinishAsync(false, summary);
                break;
        }
    }
}

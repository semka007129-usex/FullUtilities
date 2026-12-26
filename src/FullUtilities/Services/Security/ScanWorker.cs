using System.IO;
using System.Text.Json;
using FullUtilities.Core;

namespace FullUtilities.Services.Security;

/// <summary>Процесс фоновой проверки (FullUtilities.exe --scan DIR).</summary>
public static class ScanWorker
{
    private sealed class Reporter(ScanStatus status) : IScanReporter
    {
        private DateTime _lastSave;

        public void Current(string text)
        {
            // Меняется один раз на объект — сохраняем сразу, иначе окно покажет устаревшую папку
            status.Current = text;
            Save();
        }

        public void Progress(int done, int total)
        {
            status.Done = done;
            status.Total = total;
            SaveThrottled();
        }

        public void Log(LogKind kind, string text)
        {
            lock (status) status.Log.Add(new ScanLogLine { Kind = kind, Text = text });
            Save();
        }

        private void SaveThrottled()
        {
            if (DateTime.Now - _lastSave > TimeSpan.FromMilliseconds(250)) Save();
        }

        public void Save()
        {
            _lastSave = DateTime.Now;
            lock (status) ScanJob.Save(status);
        }
    }

    public static async Task RunAsync(string dir)
    {
        var status = ScanJob.Read() ?? new ScanStatus();
        status.Pid = Environment.ProcessId;
        status.State = "running";
        status.Started = DateTime.Now;
        var rep = new Reporter(status);
        rep.Save();
        AppLog.Info("scan.start", L.F("{0}: начата", status.Title) + (status.Path is null ? "" : $" · {status.Path}"));

        using var cts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                if (ScanJob.CancelRequested) { cts.Cancel(); break; }
                await Task.Delay(500);
            }
        });

        try
        {
            var summary = await ScanEngine.RunAsync(status.Kind, status.Path, rep, cts.Token);

            rep.Current(L.T("Сбор результатов"));
            var threats = await ThreatCenter.LoadAsync();
            var active = threats.Where(t => t.IsActive).ToList();
            foreach (var t in threats.Where(t => t.IsActive || t.DetectedAt >= status.Started.AddMinutes(-1)))
                rep.Log(t.IsActive ? LogKind.Error : LogKind.Warning, $"{t.TypeName}: {t.Name} — {t.Location} ({t.StatusText})");

            status.ActiveThreats = active.Count;
            status.Level = ThreatCenter.Level(threats);
            var elapsed = DateTime.Now - status.Started;
            var time = $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";

            if (summary.Cancelled)
            {
                status.State = "cancelled";
                status.Summary = L.F("Проверка остановлена · проверено объектов: {0}", summary.Checked);
            }
            else if (summary.EngineUnavailable)
            {
                status.State = "failed";
                status.Summary = L.T("Проверка невозможна: Защитник Windows отключён");
            }
            else
            {
                status.State = "done";
                status.Success = active.Count == 0;
                status.Summary = active.Count > 0
                    ? L.F("Обнаружено угроз: {0} (уровень: {1})", active.Count, ThreatItem.SeverityName(status.Level).ToLowerInvariant())
                    : summary.WithThreats > 0
                        ? L.F("Найденные угрозы уже обезврежены Защитником Windows · {0}", time)
                        : L.F("Угроз не обнаружено · проверка заняла {0}", time);
                ThreatCenter.MarkScanned(status.Kind);
            }
        }
        catch (OperationCanceledException)
        {
            status.State = "cancelled";
            status.Summary = L.T("Проверка остановлена");
        }
        catch (Exception ex)
        {
            status.State = "failed";
            status.Summary = L.T("Ошибка проверки: ") + ex.Message;
        }

        status.Finished = DateTime.Now;
        status.Current = "";
        rep.Save();
        AppLog.Write(status.State == "failed" ? LogLevel.Error : LogLevel.Info, status.State == "done" ? "scan.done" : "scan." + status.State, $"{status.Title}: {status.Summary}");
        if (status.State == "done" && status.ActiveThreats > 0)
            AppLog.Write(LogLevel.Warning, "threat.found", L.F("{0}: активных угроз — {1}", status.Title, status.ActiveThreats));
        cts.Cancel();

        // Окно программы закрыто или свёрнуто — сообщаем результат уведомлением
        var settings = ProtectionSettings.Load();
        var quietBackground = status.Origin == "background" && status.ActiveThreats == 0;
        if (settings.Notifications && !ScanJob.ViewerActive && !quietBackground && status.State != "cancelled")
        {
            var warn = status.ActiveThreats > 0 || status.State == "failed";
            await Notifier.ShowOnceAsync(L.F("{0} завершена", status.Title), status.Summary ?? "", warn);
        }
    }
}

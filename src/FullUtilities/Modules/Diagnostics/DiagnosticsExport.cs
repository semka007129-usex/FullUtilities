using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace FullUtilities.Modules.Diagnostics;

internal sealed partial class DiagnosticsView
{
    internal static string BuildReport(IEnumerable<Report> reports)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"FullUtilities   ·   {L.T("Диагностика ПК")}   ·   {DateTime.Now:G}");
        sb.AppendLine(L.T("Сверка источников помогает заметить расхождения и не доказывает подлинность устройства."));
        foreach (var r in reports)
        {
            var d = r.Device;
            sb.AppendLine().AppendLine(new string('─',64)).AppendLine(d.Name);
            sb.AppendLine(L.T("Показания")).AppendLine(d.Readings);
            foreach (var field in d.Specs.Concat(d.Board)) sb.AppendLine($"{field.Label}   {field.Value}");
            if (d.Handle is Storage.Disk { Info: { } info } && info.Rows.Length > 0)
            {
                sb.AppendLine(info.TableSource);
                if (!info.IsNvme) sb.AppendLine(L.T("ID · атрибут · текущее · худшее · порог · RAW"));
                foreach (var item in info.Rows)
                    sb.AppendLine(info.IsNvme ? $"{item.Id}   {item.Meaning}   {item.Raw}"
                        : $"{item.Id}   {item.Meaning}   {item.Current}   {item.Worst}   {item.Threshold}   {item.Raw}");
            }
            if (d.Kind == Kind.Monitor) sb.AppendLine(Displays.DescribeMarks(d));
            if (r.History.Count > 0)
            {
                var history = r.History.ToArray();
                sb.AppendLine($"{history[0].Time:T} – {history[^1].Time:T}   ·   " + L.T("Сейчас / минимум / среднее / максимум"));
                foreach (var m in Metric.Get(history))
                    if (m.Max.HasValue)
                        sb.AppendLine($"{m.Label}, {m.Unit}   {m.Format(m.Latest)} / {m.Format(m.Min)} / {m.Format(m.Mean)} / {m.Format(m.Max)}");
            }
            sb.AppendLine(L.T("Сверка модели") + "   ·   " + VerdictText(d.Verdict)).AppendLine(d.Evidence);
            sb.AppendLine(L.T("Результат теста")).AppendLine(r.Result?.Text ?? L.T("Не проверено"));
            if (r.Disk is { Statistics: { } stats } disk)
            {
                sb.AppendLine(L.F("Прочитано {0:N2} из {1:N2} MiB   ·   {2:P1}",disk.Bytes/1048576d,disk.Total/1048576d,
                    disk.Bytes/(double)Math.Max(1,disk.Total)));
                sb.AppendLine(L.F("Ошибок чтения — {0}",stats.Errors));
                for (int i=0;i<disk.Map.Length;i++)
                {
                    if (disk.Map[i] is not (Block.Error or Block.Slow)) continue;
                    sb.AppendLine($"#{i+1}   {(disk.Map[i]==Block.Error?L.T("Ошибка"):L.T("Медленно"))}   {stats.Starts[i]} – {stats.Ends[i]-1} B");
                }
            }
            if (r.Runs.Count>0) sb.AppendLine(L.T("История проверок")).AppendLine(string.Join("\n",r.Runs));
        }
        return sb.ToString();
    }

    internal static string BuildCsv(Sample[] samples)
    {
        var metrics = Metric.Get(samples).ToArray();
        string Number(double? x) => x?.ToString("0.###",CultureInfo.InvariantCulture) ?? "";
        string Header(string s) => "\"" + s.Replace("\"","\"\"") + "\"";
        int threads = samples.Select(s=>s.Threads.Length).DefaultIfEmpty().Max();
        var csv = new StringBuilder("Time");
        foreach (var m in metrics) csv.Append(',').Append(Header($"{m.Label} ({m.Unit})"));
        for (int i=0;i<threads;i++) csv.Append($",CPU #{i} (%)");
        csv.AppendLine();
        for (int i=0;i<samples.Length;i++)
        {
            var sample = samples[i];
            csv.Append(sample.Time.ToString("O",CultureInfo.InvariantCulture));
            foreach (var m in metrics) csv.Append(',').Append(Number(m.Values[i]));
            for (int j=0;j<threads;j++) csv.Append(',').Append(Number(sample.Threads.ElementAtOrDefault(j)));
            csv.AppendLine();
        }
        return csv.ToString();
    }

    private void SaveReport() => SaveFile("txt",BuildReport(_reports));
    private void SaveSamples(Report report)
    {
        if (report.History.Count==0) { _host.SetStatus(L.T("Ожидание данных датчиков…")); return; }
        SaveFile("csv",BuildCsv(report.History.ToArray()));
    }

    private void SaveFile(string ext,string text)
    {
        try
        {
            var save = new SaveFileDialog { FileName = $"FullUtilities-{DateTime.Now:yyyyMMdd-HHmmss}.{ext}",
                DefaultExt = "." + ext, Filter = $"{ext.ToUpperInvariant()}|*.{ext}", OverwritePrompt = true };
            if (save.ShowDialog(_host.Window) != true) return;
            File.WriteAllText(save.FileName,text,new UTF8Encoding(true));
            _host.SetStatus(L.F("Сохранено в {0}",save.FileName));
        }
        catch (Exception ex) { _host.SetStatus(L.F("Не удалось сохранить файл. {0}",ex.Message)); }
    }
}

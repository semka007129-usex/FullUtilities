using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FullUtilities.Services;

namespace FullUtilities.Modules.Diagnostics;

internal sealed partial class DiagnosticsView
{
    private void Details(Report report)
    {
        var d = report.Device;
        var title = new DockPanel { Margin = new(0,3,7,10) };
        title.Children.Add(Icon((int)d.Kind+1));
        title.Children.Add(Text(d.Name, size:17, bold:true));
        _body.Children.Add(title);
        switch (_page)
        {
            case 1: StoragePanel(report); break;
            case 4: MemoryPanel(report); break;
            case 5: MonitorPanel(report); break;
            default: Sensors(report); break;
        }
        if (_page == 6 && _journal.Count > 0) Card(L.T("Журнал остановок")).Children.Add(Text(string.Join("\n",_journal)));
        var result = Card(L.T("Результат теста") + (report.Finished is { } time ? $"   ·   {ModeName(report.LastMode)}   ·   {time:T}" : ""));
        result.Children.Add(Text(report.Result?.Text ?? L.T("Не проверено"), OutcomeBrush(report.Result)));
        var verify = Card(L.T("Сверка модели"));
        verify.Children.Add(Text(VerdictText(d.Verdict),VerdictColor(d.Verdict),14,true));
        var evidence = Text(d.Evidence,"B.TextDim");
        evidence.Margin = new(0,5,0,0);
        verify.Children.Add(evidence);
        if (report.Runs.Count > 1)
            Card(L.T("История проверок")).Children.Add(Text(string.Join("\n\n",report.Runs)));
    }

    private void StressControls(Report report, TextBlock readiness)
    {
        var panel = Card(L.T("Параметры нагрузки"));
        var options = new WrapPanel();
        panel.Children.Add(options);
        Options(L.T("Длительность"),[10,20,30],_duration,L.T("с"),v=>_duration=v);
        Options(L.T("Активное время"),[5,10,15],_duty,"%",v=>_duty=v);
        panel.Children.Add(Text(L.T("Один рабочий поток. Доля рабочего времени за 100 мс не равна общей загрузке. Стоп при 75 °C или потере температуры."),"B.TextDim"));
        var actions = new DockPanel { Margin = new(0,8,0,0) };
        var start = ActionButton(L.T("Начать стресс-тест"), async () => await Run([report],Mode.Stress),true);
        SetDock(start,Dock.Right);
        actions.Children.Add(start);
        actions.Children.Add(readiness);
        panel.Children.Add(actions);
        void Options(string title, int[] values, int value, string unit, Action<int> set)
        {
            var group = new StackPanel { Margin = new(0,0,24,6) };
            group.Children.Add(Text(title,"B.TextDim",12,true));
            var row = new WrapPanel { Margin = new(0,5,0,0) };
            foreach (int n in values) Chip(row, $"{n} {unit}", value == n, () => set(n));
            group.Children.Add(row);
            options.Children.Add(group);
        }
    }

    internal static string ModeName(Mode mode) => mode switch
    {
        Mode.Screen => L.T("Ручная проверка на весь экран"),
        Mode.Full => L.T("Полное чтение"),
        Mode.Benchmark => L.T("Скорость чтения"),
        Mode.ExtendedMemory => L.T("Расширенный тест памяти"),
        Mode.CpuBenchmark => L.T("Сравнение потоков CPU"),
        Mode.Stress => L.T("Стресс-тесты"),
        _ => L.T("Быстрая проверка")
    };

    private static string OutcomeBrush(Outcome? result) => result?.Success switch
    {
        true => "B.NavGreen", false => "B.NavCoral", _ => "B.TextDim"
    };

    private async Task Run(Report[] jobs, Mode mode)
    {
        if (jobs.Length == 0 || _operation != null || _host.Overlay.IsBusy) return;
        var overlay = _host.Overlay;
        string title = ModeName(mode);
        if (mode == Mode.Full && !await overlay.ConfirmAsync(title,
            L.F("Прочитать весь диск «{0}»? Это может занять несколько часов.", jobs[0].Device.Name), L.T("Начать"))) return;
        using var cts = _operation = new CancellationTokenSource();
        var container = new StackPanel();
        var scroll = new ScrollViewer { Content = container, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 430 };
        overlay.BeginContent(title, scroll, () =>
        {
            cts.Cancel();
            overlay.SetStatus(L.T("Останавливаем проверку…"));
        });
        var rows = new Dictionary<Report, StackPanel>();
        var maps = new Dictionary<Report, StorageProgressView>();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        var clock = Stopwatch.StartNew();
        timer.Tick += (_,_) => overlay.SetFooter($"{Math.Min(_duration, (int)clock.Elapsed.TotalSeconds)} / {_duration} {L.T("с")}    ·    {_duty}%    ·    " + L.T("Предел") + " 75 °C");
        if (mode == Mode.Stress) timer.Start();
        try
        {
            foreach (var r in jobs)
            {
                r.Result = new(L.T("В очереди"), null);
                if (mode == Mode.Benchmark) r.Speed = null;
                else r.Disk = null;
                r.LastMode = mode;
                r.Finished = null;
                r.Fraction = 0;
                var row = new StackPanel { Margin = new Thickness(0,0,8,12) };
                rows.Add(r,row);
                container.Children.Add(row);
                Draw(r);
            }
            int done = 0;
            void Update() => overlay.SetStatus(L.F("Обработано устройств и групп — {0} из {1}", done, jobs.Length));
            Update();
            await Checks.Run(jobs, async (r, token) =>
            {
                var disk = new Progress<DiskProgress>(p =>
                {
                    if (mode == Mode.Benchmark) r.Speed = p;
                    else r.Disk = p;
                    Draw(r);
                });
                var ram = new Progress<double>(p => { r.Fraction = p; Draw(r); });
                var sensor = new Progress<Sample>(p => { r.Record(p); Draw(r); });
                return await Checks.Test(r.Device, mode, _duration, _duty, disk, ram, sensor, token);
            }, (r) =>
            {
                Draw(r);
                if (rows[r].Tag is true || cts.IsCancellationRequested)
                {
                    done++;
                    if (!cts.IsCancellationRequested) Update();
                }
                rows[r].Tag = true;
            }, cts.Token);
            timer.Stop();
            foreach (var r in jobs)
            {
                r.Finished = DateTime.Now;
                r.Runs.Insert(0, $"{r.Finished:T}    {title}    ·    {r.Result?.Text}");
                if (r.Runs.Count > 30) r.Runs.RemoveAt(30);
            }
            if (mode == Mode.Stress)
            {
                var entry = $"{DateTime.Now:T}   {jobs[0].Device.Name}   ·   {_duration} {L.T("с")}   ·   {_duty}%   ·   {jobs[0].Result?.Text}";
                _journal.Insert(0, entry);
                AppLog.Info("diagnostics.stress", entry);
            }
            int passed = jobs.Count(j => j.Result?.Success == true);
            int failed = jobs.Count(j => j.Result?.Success == false);
            await overlay.FinishAsync(failed == 0, L.F("Пройдено — {0}   ·   ошибки — {1}   ·   без результата — {2}",
                passed, failed, jobs.Length - passed - failed), passed != jobs.Length);
        }
        finally
        {
            timer.Stop();
            _operation = null;
            Select(_page);
        }

        void Draw(Report report)
        {
            var row = rows[report];
            row.Children.Clear();
            row.Children.Add(Text(report.Device.Name, bold: true));
            row.Children.Add(Text(report.Result?.Text ?? "", OutcomeBrush(report.Result)));
            if ((mode == Mode.Benchmark ? report.Speed : report.Disk) is { } d)
            {
                if (!maps.TryGetValue(report, out var map)) maps[report] = map = new StorageProgressView();
                map.Update(d);
                row.Children.Add(map);
            }
            if (report.Device.Kind == Kind.Memory && report.Fraction > 0)
                {
                    row.Children.Add(Text(report.Fraction.ToString("P0"),"B.NavTeal"));
                    row.Children.Add(new ProgressBar { Height=6, Maximum=1, Value=report.Fraction });
                }
            if (report.Device.Kind is Kind.Cpu or Kind.Gpu)
            {
                var chart = new Charts();
                chart.Plot(report.History);
                row.Children.Add(chart);
            }
        }
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FullUtilities.UI;

namespace FullUtilities.Modules.Diagnostics;

internal sealed partial class DiagnosticsView
{
    private void Sensors(Report report)
    {
        var device = report.Device;
        bool cpu = device.Kind == Kind.Cpu;
        var readiness = Text("",size:12.5,bold:true);
        readiness.VerticalAlignment = VerticalAlignment.Center;
        readiness.Margin = new(0,0,10,0);
        if (_page == 6) StressControls(report, readiness);
        var sections = new WrapPanel { Margin = new(0,0,0,4) };
        if (_page != 6) _body.Children.Add(sections);
        var pages = new List<(string Title,FrameworkElement[] Items)>();
        int first = _body.Children.Count;
        void Collect(string title)
        {
            var cards = _body.Children.OfType<FrameworkElement>().Skip(first).ToArray();
            if (cards.Length == 0) return;
            pages.Add((title,cards));
            first = _body.Children.Count;
        }

        var charts = new Charts { Window = _window };
        var live = Card();
        if (_page != 6)
        {
            live.Children.Add(Text(device.Readings,"B.TextDim"));
            charts.Margin = new(0,12,0,0);
        }
        live.Children.Add(charts);
        var bar = new WrapPanel { Margin = new(0,7,0,0), VerticalAlignment = VerticalAlignment.Center };
        live.Children.Add(bar);
        if (cpu) live.Children.Add(SensorSetup.Panel(_host.Window));
        var group = new WrapPanel { Margin = new(0,6,6,0) };
        bar.Children.Add(group);
        var table = new StackPanel();
        var threads = new UniformGrid { Columns = 4 };
        var detail = new MetricTile { Visibility = Visibility.Collapsed, Margin = new(8,10,8,2) };
        (string Label,string Unit)? focus = null;
        string[] labels = [L.T("Показатель"), L.T("Сейчас"), L.T("Мин."), L.T("Сред."), L.T("Макс.")];
        double[] widths = [2.4,1,1,1,1];
        var rows = new List<(Grid Grid,Metric Metric)>();
        foreach (int count in new[] {30,60,120})
            Chip(group,count.ToString(),_window == count, () => { charts.Window = _window = count; Update(); }).ToolTip = L.F("Последние замеры — {0}",count);
        if (_page != 6)
        {
            Button? pause = null;
            pause = ActionButton(L.T("Пауза"), () =>
            {
                _paused = !_paused;
                pause!.Content = _paused ? L.T("Продолжить") : L.T("Пауза");
            });
            bar.Children.Add(pause);
        }
        bar.Children.Add(ActionButton(L.T("Сбросить"), () => { report.History.Clear(); Update(); }));
        bar.Children.Add(ActionButton(L.T("Экспорт CSV"), () => SaveSamples(report)));
        if (_page != 6)
            bar.Children.Add(ActionButton(L.T("Снять показания"),async () => await Run([report],Mode.Quick),true));

        var stats = Card(L.T("Датчики"));
        stats.Children.Add(Text(L.T("Статистика за выбранное число замеров. Нажмите строку для графика. Прочерк означает отсутствие данных."),"B.TextDim",12));
        stats.Children.Add(detail);
        stats.Children.Add(table);
        table.Margin = new(0,10,0,0);
        if (cpu)
        {
            var coreCard = Card(L.T("Логические процессоры"));
            coreCard.Children.Add(Text(L.T("Текущая загрузка потоков по системе, %"),"B.TextDim",12));
            coreCard.Children.Add(threads);
            threads.SizeChanged += (_,e) =>
            {
                if (e.WidthChanged) threads.Columns = Math.Clamp((int)(e.NewSize.Width/105),2,8);
            };
        }
        if (_page != 6)
        {
            Collect(L.T("Телеметрия"));
            if (device.Specs.Length > 0) Card(L.T("Характеристики")).Children.Add(Fields(device.Specs));
            Collect(L.T("Характеристики"));
            if (device.Board.Length > 0) Card(L.T("Системная плата и BIOS")).Children.Add(Fields(device.Board));
            Collect(L.T("Системная плата и BIOS"));
            if (cpu)
            {
                var bench = Card(L.T("Сравнение потоков CPU"));
                bench.Children.Add(Text(L.T("Короткая вычислительная проба сначала в одном, затем максимум в четырёх потоках. Сравнивайте повторные замеры на этом ПК. Нужен датчик температуры."),"B.TextDim"));
                var start = ActionButton(L.T("Сравнить производительность"),async () => await Run([report],Mode.CpuBenchmark));
                start.HorizontalAlignment = HorizontalAlignment.Left;
                bench.Children.Add(start);
            }
            Collect(L.T("Сравнение потоков CPU"));
            void Show(int index)
            {
                for (int i=0;i<pages.Count;i++)
                    foreach (var item in pages[i].Items) item.Visibility = index==i ? Visibility.Visible : Visibility.Collapsed;
            }
            if (pages.Count > 1)
            {
                for (int i=0;i<pages.Count;i++)
                {
                    int index = i;
                    Chip(sections,pages[i].Title, i==0,()=>Show(index));
                }
                Show(0);
            }
        }
        void Update()
        {
            var data = report.History.TakeLast(_window).ToArray();
            var latest = data.LastOrDefault();
            readiness.Text = latest?.Celsius switch
            {
                >= 75 => L.T("Температура достигла предела. Тест заблокирован."),
                >= 5 => L.T("Температура доступна. Перед нагрузкой выполняется повторный замер."),
                _ => L.T("Без достоверной температуры нагрузка не запустится.")
            };
            readiness.Foreground = Theme.Brush(latest?.Celsius is >= 5 and < 75 ? "B.NavGreen" : "B.NavGold");
            charts.Plot(report.History);
            var metrics = Metric.Get(data).ToArray();
            if (!rows.Select(r => (r.Metric.Label,r.Metric.Unit)).SequenceEqual(metrics.Select(m => (m.Label,m.Unit))))
            {
                table.Children.Clear();
                table.Children.Add(Columns(labels,widths,true));
                rows.Clear();
                foreach (var m in metrics)
                {
                    var cells = Columns([$"{m.Label}, {m.Unit}","","","",""],widths);
                    var button = new Button { Style = (Style)FindResource("PanelRowButton"), Content = cells, Padding = new(0) };
                    var key = (m.Label,m.Unit);
                    button.Click += (_,_) => { focus = focus == key ? null : key; Update(); };
                    table.Children.Add(button);
                    rows.Add((cells,m));
                }
            }
            detail.Visibility = Visibility.Collapsed;
            for (int i=0;i<metrics.Length;i++)
            {
                var m = metrics[i];
                var row = rows[i].Grid;
                bool selected = (m.Label,m.Unit) == focus;
                row.Background = selected ? Theme.Brush("B.RowSelected") : null;
                if (selected)
                {
                    detail.Visibility = Visibility.Visible;
                    detail.Update(m,data.Select(s => s.Time).ToArray());
                }
                double?[] values = [m.Latest,m.Min,m.Mean,m.Max];
                for (int n=0;n<values.Length;n++)
                {
                    var cell = (TextBlock)row.Children[n+1];
                    cell.Text = m.Format(values[n]);
                    if (n==0) cell.Foreground = Theme.Brush(m.Color);
                }
            }
            if (!cpu) return;
            var loads = latest?.Threads ?? [];
            if (loads.Length==0)
            {
                threads.Children.Clear();
                threads.Children.Add(Text(L.T("Нет показаний"),"B.TextDim"));
                return;
            }
            if (threads.Children.Count != loads.Length || threads.Children[0] is not StackPanel)
            {
                threads.Children.Clear();
                foreach (var _ in loads)
                    threads.Children.Add(new StackPanel { Margin = new(0,8,10,3),
                        Children = { Text("",size:12), new ProgressBar { Height=5,Maximum=100,Margin=new(0,4,0,0) } } });
            }
            for (int i=0;i<loads.Length;i++)
            {
                var group = ((StackPanel)threads.Children[i]).Children;
                ((TextBlock)group[0]).Text = $"#{i}    {loads[i]?.ToString("0.#",L.Culture) ?? "—"} %";
                ((ProgressBar)group[1]).Value = loads[i] ?? 0;
            }
        }
        _observers[report] = Update;
        Update();
    }
}

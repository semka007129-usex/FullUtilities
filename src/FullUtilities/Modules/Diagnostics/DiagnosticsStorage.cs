using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FullUtilities.UI;

namespace FullUtilities.Modules.Diagnostics;

internal sealed partial class DiagnosticsView
{
    private void StoragePanel(Report report)
    {
        var disk = report.Device.Handle as Storage.Disk;
        var info = disk?.Info;
        var panel = Card();
        if (info != null && disk != null)
        {
            var strip = new UniformGrid { Columns = 4, Margin = new Thickness(-3,0,-3,7) };
            panel.Children.Add(strip);
            void Stat(string label, string value, string brush)
            {
                var cell = new StackPanel();
                cell.Children.Add(Text(label, "B.TextDim", 11.5));
                cell.Children.Add(Text(value, value == "—" ? "B.TextMuted" : brush, 17, true));
                strip.Children.Add(new Border { Background = Theme.Brush("B.Window"), CornerRadius = new CornerRadius(5),
                    Margin = new Thickness(3), Padding = new Thickness(10,6,6,7), Child = cell });
            }
            Stat(L.T("Объём по IOCTL"), disk.Length > 0 ? (disk.Length / 1073741824d).ToString("N1", L.Culture) + " GiB" : "—", "B.NavBlue");
            Stat(L.T("Температура"), info.Temperature, "B.NavTeal");
            Stat(L.T("Наработка, ч"), info.Hours, "B.Text");
            Stat(L.T("Износ"), info.Wear, "B.NavViolet");
            panel.Children.Add(Text("Windows   ·   " + info.Status, info.Warning ? "B.NavCoral" : "B.Text", 12.5, true));
            if (info.Warning) panel.Children.Add(Text(L.T("Требуют внимания показания Windows или SMART."), "B.NavCoral", 12));
            panel.Children.Add(Text(L.T("Износ — оценка устройства или Windows Storage. Прочерк означает отсутствие данных."), "B.TextDim", 12));
        }
        else panel.Children.Add(Text(report.Device.Readings));

        var actions = new WrapPanel { Margin = new Thickness(0,8,0,4) };
        panel.Children.Add(actions);
        actions.Children.Add(ActionButton(L.T("Быстрое чтение"), async () => await Run([report], Mode.Quick), true));
        actions.Children.Add(ActionButton(L.T("Полное чтение"), async () => await Run([report], Mode.Full)));
        actions.Children.Add(ActionButton(L.T("Замер скорости"), async () => await Run([report], Mode.Benchmark)));
        actions.IsEnabled = disk is { Offline: false, Length: > 0, Sector: >= 512 and <= 65536 }
            && Storage.Chunk % disk.Sector == 0 && disk.Length % disk.Sector == 0;
        if (!actions.IsEnabled)
            panel.Children.Add(Text(L.T("Физическое чтение недоступно. Проверьте права и подключение."), "B.NavGold", 12));
        panel.Children.Add(Text(L.T("Только чтение. Полная проверка может занять несколько часов."), "B.TextDim",12));
        var more = new StackPanel();
        more.Children.Add(Text(L.T("Только чтение до 32 MiB/с. Быстрый тест берёт до 96 проб по 1 MiB. Полный проходит весь диск и может занять несколько часов. Медленное чтение (от 250 мс) само по себе не означает дефект."), "B.TextDim", 12));
        more.Children.Add(Text(L.T("Замер Q1T1 без записи. До 32 последовательных чтений по 1 MiB и 128 случайных по 4 KiB или по сектору, если он больше. Скорость за время запросов, без пауз. Кэш влияет на результат."), "B.TextDim", 12));
        panel.Children.Add(new Expander { Header = L.T("Как устроены проверки чтения"), Foreground=Theme.Brush("B.Text"),
            Margin = new Thickness(0,5,0,0), Content = more });
        if (info == null) return;

        var details = Card();
        var tabs = new WrapPanel();
        details.Children.Add(tabs);
        var host = new StackPanel();
        details.Children.Add(host);
        void Passport()
        {
            host.Children.Clear();
            host.Children.Add(Fields(info.Fields));
            host.Children.Add(Text(L.T("Чтение не подтверждает физическую ёмкость. Геометрия WMI округляется."), "B.TextDim", 12));
        }
        void Smart()
        {
            host.Children.Clear();
            if (info.Rows.Length == 0)
            {
                host.Children.Add(Text(L.T("SMART / NVMe Health недоступны. Возможны ограничения драйвера, прав или USB-моста."), "B.TextDim"));
                return;
            }
            host.Children.Add(Text(info.TableSource, "B.NavTeal", 13, true));
            host.Children.Add(Text(info.IsNvme
                ? L.T("Смещение в журнале контроллера указано в HEX. Предупреждения — битовая маска.")
                : L.T("ID и RAW в HEX. Названия типовые, трактовка зависит от модели. Порог показан только при наличии данных."),
                "B.TextDim", 12));
            host.Children.Add(SmartTable(info));
        }
        void Map()
        {
            host.Children.Clear();
            if (report.Disk is { } progress)
            {
                var result = new StorageProgressView();
                result.Update(progress);
                host.Children.Add(result);
                return;
            }
            if (disk is not { Length: > 0 })
            {
                host.Children.Add(Text(L.T("Физическое чтение недоступно. Проверьте права и подключение."), "B.TextDim"));
                return;
            }
            host.Children.Add(Text(L.T("План быстрого чтения. Наведите на ячейку, чтобы увидеть диапазон байт."), "B.TextDim", 12));
            var preview = new BlockMap();
            preview.Update(Storage.ReadPlan(disk.Length, false));
            host.Children.Add(preview);
        }
        void Speed()
        {
            host.Children.Clear();
            if (report.Speed is not { } speed) return;
            var result = new StorageProgressView();
            result.Update(speed);
            host.Children.Add(result);
        }
        bool showSpeed = report.LastMode == Mode.Benchmark && report.Speed != null;
        bool showMap = !showSpeed && (report.Disk != null || disk is { Length: > 0 });
        Chip(tabs, L.T("Карта чтения"), showMap, Map);
        if (report.Speed != null) Chip(tabs, L.T("Скорость чтения"), showSpeed, Speed);
        Chip(tabs, L.T("Паспорт диска"), !showMap && !showSpeed, Passport);
        Chip(tabs, "SMART / NVMe", false, Smart);
        if (showSpeed) Speed(); else if (showMap) Map(); else Passport();
    }

    private static UIElement SmartTable(Storage.Passport info)
    {
        var grid = new Grid { Margin = new Thickness(0,7,0,0), MinWidth = info.IsNvme ? 355 : 505 };
        double[] widths = info.IsNvme ? [64,0,142] : [36,0,57,57,56,110];
        foreach (var width in widths)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(width) });
        void Row(bool warning, params string[] cells)
        {
            int r = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var fill = new Border { Background = Theme.Brush(r == 0 ? "B.Control" : r % 2 == 0 ? "B.RowAlt" : "B.Row") };
            Grid.SetRow(fill,r);
            Grid.SetColumnSpan(fill, cells.Length);
            grid.Children.Add(fill);
            for (int c = 0; c < cells.Length; c++)
            {
                string key = r == 0 ? "B.TextDim" : warning ? "B.NavCoral" : c == 0 ? "B.NavBlue" : "B.Text";
                var item = Text(c == 1 && warning ? "!  " + cells[c] : cells[c], key, 12, warning || r == 0);
                if (r != 0 && (c == 0 || !info.IsNvme && c == cells.Length - 1))
                    item.FontFamily = new System.Windows.Media.FontFamily("Consolas");
                item.TextAlignment = c >= 2 ? TextAlignment.Right : TextAlignment.Left;
                item.Margin = new Thickness(6,5,6,5);
                Grid.SetColumn(item,c);
                Grid.SetRow(item,r);
                grid.Children.Add(item);
            }
        }
        if (info.IsNvme) Row(false, "HEX", L.T("Показатель"), L.T("Значение"));
        else Row(false, "ID", L.T("Атрибут"), L.T("Тек."), L.T("Худш."), L.T("Порог"), "RAW");
        foreach (var entry in info.Rows)
        {
            if (info.IsNvme) Row(entry.Warning, entry.Id, entry.Meaning, entry.Raw);
            else Row(entry.Warning, entry.Id, entry.Meaning, entry.Current, entry.Worst, entry.Threshold, entry.Raw);
        }
        return new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }
}

internal sealed class StorageProgressView : StackPanel
{
    private readonly StackPanel _rates = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _summary = DiagnosticsView.Text("", "B.NavTeal", 13, true);
    private readonly TextBlock _detail = DiagnosticsView.Text("", "B.TextDim", 12);
    private readonly TextBlock _note = DiagnosticsView.Text("", "B.TextDim", 12);
    private readonly BlockMap _map = new();
    private readonly UniformGrid _bins = new() { Columns = 5, Margin = new Thickness(0,5,0,4) };
    private readonly TextBlock[] _counts = new TextBlock[5];

    public StorageProgressView()
    {
        Children.Add(_rates);
        Children.Add(_summary);
        Children.Add(_detail);
        Children.Add(_map);
        Children.Add(_bins);
        Children.Add(_note);
        string[] labels = ["< 5", "5 – <20", "20 – <50", "50 – <250", "≥ 250"];
        for (int i = 0; i < labels.Length; i++)
        {
            var bin = new StackPanel();
            bin.Children.Add(DiagnosticsView.Text(labels[i] + " " + L.T("мс"), "B.TextDim", 11.5));
            _counts[i] = DiagnosticsView.Text("", i == 4 ? "B.NavGold" : "B.Text", 14, true);
            bin.Children.Add(_counts[i]);
            _bins.Children.Add(new Border { Background = Theme.Brush("B.Window"), CornerRadius = new CornerRadius(4),
                Child = bin, Margin = new Thickness(1), Padding = new Thickness(6,4,4,4) });
        }
    }

    public void Update(DiskProgress p)
    {
        _bins.Visibility = p.Statistics == null ? Visibility.Collapsed : Visibility.Visible;
        _map.Visibility = p.Map.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (p.Map.Length > 0) _map.Update(p);
        if (p.Benchmark is { } b)
        {
            _rates.Visibility = Visibility.Visible;
            _rates.Children.Clear();
            double Rate(ReadRate r) => r.Count>0 && r.Seconds>0 ? r.MiB : 0;
            double max = Math.Max(1,Math.Max(Rate(b.Sequential),Rate(b.Random)));
            void ShowRate(ReadRate rate, string label, int target, string color)
            {
                var name = DiagnosticsView.Text($"{label}   ·   {rate.Count}/{target}","B.TextDim",12.5,true);
                name.Margin = new Thickness(0,8,0,4);
                _rates.Children.Add(name);
                _rates.Children.Add(DiagnosticsView.Text(rate.Summary,color,16,true));
                var track = new Grid { Height = 7, Background = Theme.Brush("B.Control"), Margin = new Thickness(0,5,0,8) };
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Rate(rate),GridUnitType.Star) });
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(max-Rate(rate),GridUnitType.Star) });
                track.Children.Add(new Border { Background = Theme.Brush(color), CornerRadius = new CornerRadius(3) });
                _rates.Children.Add(track);
            }
            ShowRate(b.Sequential,L.T("Последовательное чтение") + "   ·   1 MiB",b.SequentialTarget,"B.NavTeal");
            ShowRate(b.Random,L.T("Случайное чтение") + $"   ·   {b.Random.BlockBytes / 1024} KiB",b.RandomTarget,"B.NavBlue");
            _summary.Visibility = _detail.Visibility = Visibility.Collapsed;
            _note.Text = L.F("Прочитано {0:N2} из {1:N2} MiB   ·   {2:P1}", p.Bytes / 1048576d, p.Total / 1048576d, p.Bytes / (double)Math.Max(1, p.Total));
            return;
        }
        if (p.Statistics is not { } s) return;
        long count = s.Bins.Sum();
        string speed = s.Time.TotalSeconds > 0 && p.Bytes > 0 ? (p.Bytes / 1048576d / s.Time.TotalSeconds).ToString("N1", L.Culture) : "—";
        string avg = count > 0 ? (s.TotalLatency / count).ToString("N2", L.Culture) : "—";
        _summary.Text = L.F("Средняя скорость {0} MiB/с   ·   {1}   ·   ошибок {2}", speed, s.Time.ToString(@"d\.hh\:mm\:ss"), s.Errors);
        _detail.Text = L.F("Смещение {0:N2} MiB   ·   задержка в среднем {1} мс   ·   максимум {2:N2} мс",
            s.LastOffset / 1048576d, avg, s.Maxima.Max());
        for (int i = 0; i < _counts.Length; i++) _counts[i].Text = s.Bins[i].ToString("N0", L.Culture);
        _note.Text = s.Sampled ? L.T("Ячейка — проба 1 MiB. Ниже карты — число успешных чтений по задержке.")
            : L.T("Ячейка — диапазон диска. Ниже карты — число успешных чтений по задержке.");
        if (s.FirstError is long offset) _note.Text += "  " + L.F("Первая ошибка на смещении {0:N0} Б.", offset);
    }
}

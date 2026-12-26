using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using FullUtilities.Core;
using FullUtilities.Services;
using FullUtilities.Services.SystemInfo;
using FullUtilities.UI.Controls;

namespace FullUtilities.Modules.TaskManager;

/// <summary>Вкладка «Производительность»: графики ЦП, памяти, диска, сети и видеокарты.</summary>
public sealed class PerformanceTab : ScrollViewer
{
    private sealed class Card
    {
        public required TextBlock Value { get; init; }
        public required TextBlock Details { get; init; }
        public LineChart? Chart { get; init; }
    }

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private PerfMonitor? _monitor;
    private readonly Card _cpu, _ram, _disk, _net, _gpu, _sys;
    private bool _busy;

    public PerformanceTab()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 8, 0) };
        Content = grid;

        _cpu = AddCard(grid, "", L.T("Процессор"), PerfMonitor.CpuName, Color.FromRgb(0x4D, 0xA3, 0xFF), 100);
        _ram = AddCard(grid, "", L.T("Память"), L.T("Оперативная память"), Color.FromRgb(0xA3, 0x71, 0xF7), 100);
        _disk = AddCard(grid, "", L.T("Диск"), L.T("Все физические диски"), Color.FromRgb(0x3F, 0xB9, 0x50), 100);
        _net = AddCard(grid, "", L.T("Сеть"), L.T("Все сетевые адаптеры"), Color.FromRgb(0xE3, 0xA8, 0x2B), 0);
        _gpu = AddCard(grid, "", L.T("Видеокарта"), L.T("Загрузка 3D"), Color.FromRgb(0xE5, 0x53, 0x4B), 100);
        _sys = AddCard(grid, "", L.T("Система"), L.T("Сводка"), Colors.Gray, -1);

        _timer.Tick += async (_, _) => await TickAsync();
        Loaded += (_, _) => { _monitor ??= new PerfMonitor(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    private Card AddCard(Panel grid, string glyph, string title, string subtitle, Color color, double max)
    {
        var res = Application.Current.Resources;
        var stack = new StackPanel();
        var header = new DockPanel();
        var value = new TextBlock { FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(value, Dock.Right);
        header.Children.Add(value);
        var titles = new StackPanel { Orientation = Orientation.Horizontal };
        titles.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)res["F.Icons"], FontSize = 17, Foreground = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Center });
        var t = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
        t.Children.Add(new TextBlock { Text = L.T(title), FontSize = 16.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)res["B.Text"] });
        t.Children.Add(new TextBlock { Text = subtitle, FontSize = 13, Foreground = (Brush)res["B.TextMuted"], TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300 });
        titles.Children.Add(t);
        header.Children.Add(titles);
        stack.Children.Add(header);

        LineChart? chart = null;
        if (max >= 0)
        {
            chart = new LineChart { Height = 110, Maximum = max, Color = color, Margin = new Thickness(0, 12, 0, 0) };
            stack.Children.Add(chart);
        }
        var details = new TextBlock { FontSize = 13.5, Foreground = (Brush)res["B.TextDim"], Margin = new Thickness(0, 10, 0, 0), LineHeight = 19, TextWrapping = TextWrapping.Wrap };
        stack.Children.Add(details);

        grid.Children.Add(new Border { Style = (Style)res["Card"], Padding = new Thickness(18, 14, 18, 14), Margin = new Thickness(0, 0, 10, 10), Child = stack });
        return new Card { Value = value, Details = details, Chart = chart };
    }

    private async Task TickAsync()
    {
        if (_busy || _monitor is null) return;
        _busy = true;
        try
        {
            var s = await Task.Run(_monitor.Sample);

            _cpu.Value.Text = TabUi.Percent(s.Cpu);
            _cpu.Chart!.Push(s.Cpu);
            _cpu.Details.Text = L.F("Логических процессоров: {0}\nПроцессов: {1} · потоков: {2} · дескрипторов: {3}",
                PerfMonitor.LogicalProcessors, s.Processes, s.Threads, s.Handles);

            _ram.Value.Text = TabUi.Percent(s.RamPercent);
            _ram.Chart!.Push(s.RamPercent);
            _ram.Details.Text = L.F("Используется: {0} из {1} · доступно {2}\nВыделено (с файлом подкачки): {3} из {4}",
                Format.Size(s.RamUsed), Format.Size(s.RamTotal), Format.Size(s.RamTotal - s.RamUsed), Format.Size(s.Committed), Format.Size(s.CommitLimit));

            _disk.Value.Text = TabUi.Percent(s.DiskActive);
            _disk.Chart!.Push(s.DiskActive);
            _disk.Details.Text = L.F("Активность: {0}\nЧтение: {1} · запись: {2}", TabUi.Percent(s.DiskActive), Speed(s.DiskRead), Speed(s.DiskWrite));

            var net = s.NetReceive + s.NetSend;
            _net.Value.Text = Bits(net);
            _net.Chart!.Push(net);
            _net.Details.Text = L.F("Получение: {0}\nОтправка: {1}", Bits(s.NetReceive), Bits(s.NetSend));

            _gpu.Value.Text = TabUi.Percent(s.Gpu);
            _gpu.Chart!.Push(s.Gpu);
            _gpu.Details.Text = L.T("Суммарная загрузка 3D-движка всеми приложениями");

            _sys.Value.Text = "";
            _sys.Details.Text = L.F("Время работы: {0}\nПроцессов: {1}\nПотоков: {2}\nДескрипторов: {3}\nОперативная память: {4}",
                TabUi.Duration(s.Uptime), s.Processes, s.Threads, s.Handles, Format.Size(s.RamTotal));
        }
        catch (Exception ex) { AppLog.Error("taskmgr.perf", L.T("Ошибка счётчиков производительности"), ex); }
        finally { _busy = false; }
    }

    private static string Speed(double bytesPerSecond) =>
        bytesPerSecond >= 1048576 ? L.F("{0} МБ/с", (bytesPerSecond / 1048576).ToString("0.0", L.Culture))
        : L.F("{0} КБ/с", (bytesPerSecond / 1024).ToString("0", L.Culture));

    private static string Bits(double bytesPerSecond)
    {
        var bits = bytesPerSecond * 8;
        return bits >= 1e6 ? L.F("{0} Мбит/с", (bits / 1e6).ToString("0.0", L.Culture)) : L.F("{0} Кбит/с", (bits / 1e3).ToString("0", L.Culture));
    }
}

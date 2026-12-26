using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FullUtilities.UI;

namespace FullUtilities.Modules.Diagnostics;

public sealed class DiagnosticsModule : IUtilityModule
{
    public string Id => "diagnostics";
    public string Title => L.T("Диагностика ПК");
    public string Glyph => "\uE9D9";
    public bool IsAvailable => true;
    public string? Badge => null;
    public FrameworkElement CreateView(IAppHost host) => new DiagnosticsView(host);
}

internal sealed partial class DiagnosticsView : DockPanel, IRefreshableView
{
    private readonly IAppHost _host;
    private readonly StackPanel _body = new();
    private readonly StackPanel _header = new();
    private readonly StackPanel _loadingPanel = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly string[] _titles = [L.T("Обзор"), L.T("Накопители"), L.T("Процессор"), L.T("Видеокарты"),
        L.T("Память"), L.T("Мониторы"), L.T("Стресс-тесты")];
    private readonly string[] _descriptions =
    [
        L.T("SMART и ресурс, выборочное или полное чтение с картой блоков"),
        L.T("CPUID, ядра, частота и нагрузка процессора"),
        L.T("Идентификаторы PCI, видеопамять и показания адаптеров"),
        L.T("Модули памяти и проверка данных в выделенном буфере"),
        L.T("EDID и ручной поиск дефектов пикселей на цветных заливках"),
        L.T("Раздельные тесты CPU и GPU с контролем температуры")
    ];
    private readonly RadioButton[] _tabs = new RadioButton[7];
    private readonly int[] _choice = new int[7];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<Report> _reports = [];
    internal IReadOnlyList<Report> Reports => _reports;
    private readonly List<string> _journal = [];
    private int _page, _duration = 10, _duty = 5;
    private bool _loading, _sampling;
    private Report? _active;
    private readonly Dictionary<Report,Action> _observers = [];
    private readonly Button _save, _refresh;
    private bool _paused;
    private int _window = 60;
    private CancellationTokenSource? _operation;

    internal DiagnosticsView(IAppHost host)
    {
        _host = host;
        Margin = new Thickness(24,18,18,12);
        var header = _header;
        var message = Text(L.T("Получаем сведения об устройствах…"), "B.TextDim");
        message.Margin = new(0,14,0,0);
        _loadingPanel.Children.Add(new UI.Controls.Spinner { HorizontalAlignment = HorizontalAlignment.Center });
        _loadingPanel.Children.Add(message);
        SetDock(header, Dock.Top);
        Children.Add(header);
        var top = new DockPanel();
        header.Children.Add(top);
        _save = ActionButton(L.T("Отчёт"), SaveReport);
        _refresh = ActionButton(L.T("Обновить"), async () => await RefreshAsync());
        _save.ToolTip = L.T("Сохранить сведения об устройствах и результаты в файл TXT");
        _refresh.ToolTip = L.T("Заново определить устройства и сбросить замеры") + "  ·  F5";
        foreach (var b in new[] {_save, _refresh})
        {
            SetDock(b, Dock.Right);
            top.Children.Add(b);
        }
        var heading = Text(L.T("Диагностика ПК"), size: 23, bold: true);
        heading.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(heading);
        var tabs = new WrapPanel { Margin = new Thickness(0,14,0,10) };
        header.Children.Add(tabs);
        for (int i = 0; i < _titles.Length; i++)
        {
            int index = i;
            _tabs[i] = Chip(tabs, _titles[i], i == 0, () => Select(index));
        }
        _scroll.Content = _body;
        Children.Add(_scroll);
        _timer.Tick += async (_, _) => await SampleAsync();
        Loaded += (_, _) => _timer.Start();
        Unloaded += (_, _) => { _timer.Stop(); _operation?.Cancel(); _ = Task.Run(HardwareSensors.Close); };
        Select(0);
    }

    internal static TextBlock Text(string text, string brush = "B.Text", double size = 13, bool bold = false) => new()
    {
        Text = text, Foreground = Theme.Brush(brush), FontSize = size + 1.5, Tag = L.NoTranslate,
        TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
    };

    private static RadioButton Chip(Panel target, string label, bool selected, Action choose)
    {
        var chip = new RadioButton { Content = label, Style = (Style)Application.Current.FindResource("Chip"),
            IsChecked = selected, Margin = new Thickness(0,0,6,6), ToolTip = label };
        chip.Checked += (_,_) => choose();
        target.Children.Add(chip);
        return chip;
    }

    private Button ActionButton(string label, Action click, bool primary = false)
    {
        var b = new Button { Content = label, IsEnabled = !_loading,
            Margin = new Thickness(0,4,8,4), Style = (Style)FindResource(primary ? "PrimaryButton" : "GhostButton") };
        b.Click += (_,_) => { if (_operation == null && !_host.Overlay.IsBusy) click(); };
        return b;
    }

    private StackPanel Card(string? title = null)
    {
        var content = new StackPanel();
        if (title != null)
        {
            var heading = Text(title, size: 14.5, bold: true);
            heading.Margin = new Thickness(0,0,0,7);
            content.Children.Add(heading);
        }
        _body.Children.Add(new Border { Style = (Style)FindResource("Card"), Padding = new Thickness(16,12,16,12),
            Margin = new Thickness(0,0,6,10), Child = content });
        return content;
    }

    internal void SetLoading(bool value)
    {
        if (_loading == value) return;
        _loading = value;
        _header.Visibility = _scroll.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        // The last child fills the dock. Attach the animated spinner only during detection.
        if (value) Children.Add(_loadingPanel);
        else Children.Remove(_loadingPanel);
    }

    public async Task RefreshAsync()
    {
        if (_loading || _operation != null) return;
        SetLoading(true);
        _host.SetStatus(L.T("Получаем сведения об устройствах…"));
        using var limit = new SemaphoreSlim(2);
        async Task<Device[]> Fetch(Func<Task<Device[]>> get)
        {
            await limit.WaitAsync();
            try { return await Task.Run(get).WaitAsync(TimeSpan.FromSeconds(30)); }
            catch (Exception) { return []; }
            finally { limit.Release(); }
        }
        Device[][] groups;
        try
        {
            groups = await Task.WhenAll(Fetch(() => Task.FromResult(Storage.Discover())),
                Fetch(() => Task.FromResult(Compute.Discover())), Fetch(Ram.Discover),
                Fetch(() => Task.FromResult(Displays.Discover())));
        }
        finally { SetLoading(false); }
        LoadReports(groups.SelectMany(items => items));
        if (IsLoaded) _host.SetStatus(L.F("Обнаружено устройств и групп памяти — {0}", _reports.Count));
    }

    internal void LoadReports(IEnumerable<Device> devices)
    {
        _reports.Clear();
        _reports.AddRange(devices.Select(d => new Report(d)));
        Array.Clear(_choice);
        Select(_page);
    }

    private async Task SampleAsync()
    {
        if (_sampling || _paused || _operation != null || _loading || _observers.Count == 0) return;
        _sampling = true;
        try
        {
            await Task.WhenAll(_observers.Keys.ToArray().Select(async target =>
            {
                var point = await Task.Run(() => target.Device.Kind == Kind.Memory
                    ? new Sample(Ram.LoadPercent(), null, null) : Compute.Measure(target.Device));
                if (IsLoaded && _operation == null && !_paused && _observers.TryGetValue(target,out var update))
                {
                    target.Record(point);
                    update();
                }
            }));
        }
        finally { _sampling = false; }
    }

    internal void Select(int page)
    {
        _page = page;
        _body.Children.Clear();
        _scroll.ScrollToHome();
        _observers.Clear();
        _paused = false;
        _save.IsEnabled = _reports.Count > 0 && !_loading;
        _refresh.IsEnabled = !_loading;
        _active = null;
        if (page == 0) { Overview(); return; }
        var items = _reports.Where(r => page == 6 ? r.Device.Kind is Kind.Cpu or Kind.Gpu : (int)r.Device.Kind == page - 1).ToArray();
        if (items.Length == 0)
        {
            Card(_titles[page]).Children.Add(Text(_descriptions[page-1], "B.TextDim"));
            _body.Children.Add(Text(Empty(page), "B.TextDim"));
        }
        else
        {
            if (items.Length > 1)
            {
                var picker = new WrapPanel();
                _body.Children.Add(picker);
                for (int i = 0; i < items.Length; i++)
                {
                    int n = i;
                    Chip(picker, $"#{i+1}   {items[i].Device.Name}", _choice[page] == i,
                        () => { _choice[page] = n; Select(page); }).MaxWidth = 390;
                }
            }
            _active = items[_choice[page]];
        }
        if (_active != null) Details(_active);
    }

    private static string Empty(int page) => page switch
    {
        1 => L.T("Накопители не обнаружены или доступ закрыт."),
        2 => L.T("Сведения о процессоре недоступны."),
        3 => L.T("Графические адаптеры недоступны."),
        4 => L.T("Сведения о памяти недоступны."),
        5 => L.T("Нет активных дисплеев."),
        _ => L.T("Нет доступного CPU или GPU для теста.")
    };

    private static string VerdictText(Verdict value) => value switch
    {
        Verdict.Match => L.T("Согласуется"),
        Verdict.Mismatch => L.T("Найдено несоответствие"),
        _ => L.T("Недостаточно данных")
    };

    private void Overview()
    {
        var summary = new UniformGrid { Columns = 3, Margin = new(0,0,0,10) };
        _body.Children.Add(summary);
        foreach (var kind in new[] {Kind.Cpu,Kind.Gpu,Kind.Memory})
        {
            var r = _reports.Where(x => x.Device.Kind == kind).ElementAtOrDefault(_choice[(int)kind+1]);
            var tile = new MetricTile(true);
            var row = new Button { Style = (Style)FindResource("PanelRowButton"), Content = tile, Padding = new(13,10,13,7) };
            row.Click += (_,_) => _tabs[(int)kind+1].IsChecked = true;
            summary.Children.Add(new Border { Style = (Style)FindResource("Card"), Padding = new Thickness(0),
                Margin = new Thickness(0,0,7,0), Child = row });
            string label = kind switch {Kind.Cpu => "CPU",Kind.Gpu => "GPU",_=>L.T("Память")};
            void UpdateTile()
            {
                Sample[] samples = r?.History.TakeLast(60).ToArray() ?? [];
                tile.Update(new(label, "%", samples.Select(s=>s.Load).ToArray(), Colors[(int)kind],100),
                    samples.Select(s=>s.Time).ToArray());
            }
            UpdateTile();
            if (r != null)
            {
                row.ToolTip = r.Device.Name;
                _observers.Add(r,UpdateTile);
            }
        }
        var intro = Card();
        var actions = new DockPanel();
        var run = ActionButton(L.T("Проверить всё"), async () => await Run(_reports.ToArray(), Mode.Quick), true);
        run.IsEnabled &= _reports.Count > 0;
        SetDock(run, Dock.Right);
        run.VerticalAlignment = VerticalAlignment.Center;
        run.Margin = new Thickness(12,0,0,0);
        actions.Children.Add(run);
        var copy = new StackPanel();
        copy.Children.Add(Text(L.T("Быстрая диагностика"), size: 16, bold: true));
        var note = Text(L.T("Выборочное чтение, тест буфера ОЗУ, EDID и замеры CPU/GPU без нагрузки."), "B.TextDim");
        note.Margin = new Thickness(0,5,0,0);
        copy.Children.Add(note);
        actions.Children.Add(copy);
        intro.Children.Add(actions);
        int passed = _reports.Count(r => r.Result?.Success == true);
        int failed = _reports.Count(r => r.Result?.Success == false);
        if (_reports.Any(r => r.Result != null))
        {
            var totals = Text(L.F("Пройдено — {0}   ·   ошибки — {1}   ·   без результата — {2}", passed,failed,_reports.Count-passed-failed),
                failed == 0 ? "B.Text" : "B.NavCoral",13,true);
            totals.Margin = new(0,8,0,0);
            intro.Children.Add(totals);
        }
        var table = Card(L.T("Оборудование"));
        table.Margin = new(-6,0,-6,0);
        table.Children.Add(Columns([L.T("Устройство"), L.T("Результат теста"), L.T("Сверка модели")], [2.4,1,1.3], true));
        for (int page = 1; page <= 5; page++)
        {
            int target = page;
            var group = _reports.Where(r => (int)r.Device.Kind == page - 1).ToArray();
            if (group.Length == 0)
            {
                var missing = Text(Empty(target),"B.TextDim");
                missing.Margin = new(8,8,0,8);
                table.Children.Add(missing);
            }
            for (int i=0;i<group.Length;i++)
            {
                int choice = i;
                var r = group[i];
                var d = r.Device;
                var grid = Columns(["",Status(r.Result),VerdictText(d.Verdict)], [2.4,1,1.3]);
                ((TextBlock)grid.Children[1]).Foreground = Theme.Brush(OutcomeBrush(r.Result));
                ((TextBlock)grid.Children[2]).Foreground = Theme.Brush(VerdictColor(d.Verdict));
                var label = new DockPanel {Margin = new(8,5,8,5)};
                label.Children.Add(Icon(page));
                var block = new StackPanel();
                block.Children.Add(Text(_titles[page],Colors[page-1],11.5,true));
                block.Children.Add(Text(d.Name, size:13, bold:true));
                label.Children.Add(block);
                grid.Children.Add(label);
                var button = new Button { Style = (Style)FindResource("PanelRowButton"), Content = grid,
                    Padding = new Thickness(0), ToolTip = r.Result?.Text ?? _descriptions[page-1] };
                button.Click += (_,_) => { _choice[target] = choice; _tabs[target].IsChecked = true; };
                table.Children.Add(button);
                table.Children.Add(new Border { Height=1, Background=Theme.Brush("B.Border") });
            }
        }
        table.Children.Add(ActionButton(_descriptions[5] + "   ›", () => _tabs[6].IsChecked=true));
        var disclaimer = Text(L.T("Сверка источников помогает заметить расхождения и не доказывает подлинность устройства."), "B.TextDim", 12);
        disclaimer.Margin = new Thickness(2,8,6,0);
        _body.Children.Add(disclaimer);
    }

    private static readonly string[] Colors = ["B.NavBlue","B.NavTeal","B.NavViolet","B.NavGold","B.NavGreen","B.NavCoral"];

    private TextBlock Icon(int page)
    {
        string[] glyphs = ["\uEDA2", "\uE950", "\uE7F4", "\uE964", "\uE7F4", "\uE9D9"];
        var icon = Text(glyphs[page-1], Colors[page-1], 19);
        icon.FontFamily = (FontFamily)FindResource("F.Icons");
        icon.Width = 32;
        icon.VerticalAlignment = VerticalAlignment.Center;
        return icon;
    }

    private static string Status(Outcome? outcome) => outcome?.Success switch
    {
        true => L.T("Пройдено"), false => L.T("Ошибка"),
        _ => outcome == null ? L.T("Не проверено") : L.T("Без итога")
    };

    private static string VerdictColor(Verdict v) => v switch
    {
        Verdict.Match => "B.NavGreen", Verdict.Mismatch => "B.NavCoral", _ => "B.TextDim"
    };

    private static Grid Columns(string[] labels, double[] widths, bool header = false)
    {
        var grid = new Grid();
        if (header) grid.Background = Theme.Brush("B.Control");
        for (int i = 0; i < labels.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[i],GridUnitType.Star) });
            var value = Text(labels[i], header ? "B.TextDim" : "B.Text", header?11.8:12.5, header);
            value.Margin = new(8,6,6,6);
            value.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(value,i);
            grid.Children.Add(value);
        }
        return grid;
    }

    private static Grid Fields(params (string Label,string Value)[] pairs)
    {
        var table = new Grid();
        foreach (var (label,value) in pairs)
        {
            int i = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var row = Columns([label, string.IsNullOrWhiteSpace(value) ? "—" : value], [1,1.7]);
            ((TextBlock)row.Children[0]).Foreground = Theme.Brush("B.TextDim");
            if (i%2 == 0) row.Background = Theme.Brush("B.RowAlt");
            Grid.SetRow(row,i);
            table.Children.Add(row);
        }
        return table;
    }
}

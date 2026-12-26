using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using FullUtilities.UI;
using static FullUtilities.Modules.Diagnostics.DiagnosticsView;

namespace FullUtilities.Modules.Diagnostics;

internal sealed record Metric(string Label, string Unit, double?[] Values, string Color = "B.NavTeal", double Range = 0)
{
    internal string Format(double? v) => v?.ToString("0.#", L.Culture) ?? "—";
    internal double? Latest => Values.LastOrDefault();
    internal double? Min => Values.Min();
    internal double? Max => Values.Max();
    internal double? Mean => Values.Average();
    internal static IEnumerable<Metric> Get(Sample[] samples)
    {
        yield return new(L.T("Нагрузка"), "%", samples.Select(s => s.Load).ToArray(), "B.NavTeal",100);
        yield return new(L.T("Частота"), L.T("МГц"), samples.Select(s => s.MHz).ToArray(), "B.NavBlue");
        yield return new(L.T("Температура"), "°C", samples.Select(s => s.Celsius).ToArray(), "B.NavGold",100);
        foreach (var key in samples.SelectMany(s => s.Extra).Select(e => (e.Label,e.Unit)).Distinct())
            yield return new(key.Label, key.Unit, samples.Select(s =>
                s.Extra.FirstOrDefault(e => (e.Label,e.Unit) == key).Value).ToArray(), "B.NavViolet", key.Unit == "%" ? 100 : 0);
    }
}

// One drawing per plot. Missing values break the line and never count as zero.
internal sealed class TracePlot : FrameworkElement
{
    private Metric _metric = new("", "", []);
    private DateTime[] _times = [];
    internal double Top => Math.Max(_metric.Range, Math.Ceiling(_metric.Max ?? 0));
    public TracePlot()
    {
        Height = 76;
        ToolTip = "—";
        ToolTipService.SetInitialShowDelay(this, 80);
        MouseMove += (_,e) =>
        {
            if (_metric.Values.Length == 0) return;
            int index = Math.Clamp((int)Math.Round((e.GetPosition(this).X - 3) / Math.Max(1,ActualWidth-6) *
                (_metric.Values.Length - 1)),0,_metric.Values.Length-1);
            ToolTip = $"{_times[index]:HH:mm:ss}   ·   {_metric.Label}   {_metric.Format(_metric.Values[index])} {_metric.Unit}";
        };
    }

    internal void Update(Metric metric, DateTime[] times)
    {
        _metric = metric;
        _times = times;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 7 || h < 7) return;
        dc.DrawRoundedRectangle(Theme.Brush("B.Window"), null, new Rect(0,0,w,h), 5, 5);
        var grid = new Pen(Theme.Brush("B.Border"),0.7);
        for (int i=1;i<4;i++) dc.DrawLine(grid,new(0,h*i/4),new(w,h*i/4));
        for (int i=1;i<8;i++) dc.DrawLine(grid,new(w*i/8,0),new(w*i/8,h));
        var stroke = Theme.Brush(_metric.Color);
        var fill = stroke.Clone();
        fill.Opacity = 0.14;
        var line = new Pen(stroke,1.8);
        var data = _metric.Values;
        double max = Math.Max(1,Top);
        Point? previous = null;
        for (int i = 0; i < data.Length; i++)
        {
            if (data[i] is not double v) { previous = null; continue; }
            var p = new Point(3 + (w-6)*i/Math.Max(1,data.Length-1), h-3-(h-6)*Math.Clamp(v/max,0,1));
            if (previous is Point last)
            {
                var area = new StreamGeometry();
                using (var ctx = area.Open())
                {
                    ctx.BeginFigure(last,true,true);
                    ctx.LineTo(p,false,false);
                    ctx.LineTo(new(p.X,h-1),false,false);
                    ctx.LineTo(new(last.X,h-1),false,false);
                }
                dc.DrawGeometry(fill,null,area);
                dc.DrawLine(line,last,p);
            }
            if (previous == null || i == data.Length-1) dc.DrawEllipse(stroke,null,p,2.5,2.5);
            previous = p;
        }
    }
}

internal sealed class MetricTile : StackPanel
{
    private readonly TextBlock _title = Text("", "B.TextDim",12.5,true);
    private readonly TextBlock _value = Text("",size:20,bold:true);
    private readonly TracePlot _plot = new();
    private readonly TextBlock _axis = Text("","B.TextDim",11.5);
    public MetricTile(bool compact = false)
    {
        if (compact) { _plot.Height = 40; _axis.Visibility = Visibility.Collapsed; }
        _plot.Margin = new(0,5,0,4);
        Children.Add(_title);
        Children.Add(_value);
        Children.Add(_plot);
        Children.Add(_axis);
    }
    internal void Update(Metric m, DateTime[] times)
    {
        _title.Text = m.Label;
        _value.Text = m.Latest.HasValue ? $"{m.Format(m.Latest)} {m.Unit}" : "—";
        _value.Foreground = Theme.Brush(m.Color);
        _plot.Update(m,times);
        _axis.Text = m.Latest.HasValue ? $"0 – {_plot.Top:N0} {m.Unit}" : L.T("Нет показаний");
    }
}

internal sealed class Charts : StackPanel
{
    private readonly MetricTile[] _tiles = [new(),new(),new()];
    private readonly TextBlock _caption = Text("", "B.TextDim", 11.5);
    internal int Window = 60;
    public Charts()
    {
        var panels = new UniformGrid { Columns = 3 };
        foreach (var tile in _tiles)
        {
            tile.Margin = new(0,0,10,6);
            panels.Children.Add(tile);
        }
        Children.Add(panels);
        Children.Add(_caption);
    }

    public void Plot(Queue<Sample> samples)
    {
        var selected = samples.TakeLast(Window).ToArray();
        var times = selected.Select(s => s.Time).ToArray();
        int i = 0;
        foreach (var m in Metric.Get(selected).Take(3)) _tiles[i++].Update(m,times);
        _caption.Text = times.Length == 0 ? L.T("Ожидание данных датчиков…")
            : $"{times[0]:T}  –  {times[^1]:T}    ·    " + L.F("Замеров — {0}. Наведите на график для просмотра значений.",times.Length);
    }
}

internal sealed class BlockMap : StackPanel
{
    private readonly UniformGrid _grid = new() { Columns = 16, Margin = new Thickness(0, 8, 0, 6) };
    private readonly TextBlock _caption = DiagnosticsView.Text("");
    private readonly TextBlock _legend = DiagnosticsView.Text("", "B.TextDim", 12);
    private static readonly string[] Colors = ["B.Control", "B.NavGreen", "B.NavGold", "B.NavCoral"];
    private static readonly string[] Marks = ["·", "✓", "~", "!"];

    public BlockMap()
    {
        Children.Add(_caption);
        Children.Add(_grid);
        Children.Add(_legend);
    }

    public void Update(DiskProgress progress)
    {
        _caption.Text = L.F("Прочитано {0:N2} из {1:N2} MiB   ·   {2:P1}",
            progress.Bytes / 1048576d, progress.Total / 1048576d, (double)progress.Bytes / Math.Max(1, progress.Total));
        string[] labels = [L.T("Не проверено"), L.T("Прочитано"), L.T("Медленно"), L.T("Ошибка")];
        _legend.Text = string.Join("    ", labels.Select((label,i) => $"{Marks[i]} {label} ({progress.Map.Count(b => (int)b == i)})"));
        if (_grid.Children.Count != progress.Map.Length)
        {
            _grid.Columns = progress.Map.Length > 96 ? 32 : 16;
            _grid.Children.Clear();
            foreach (var _ in progress.Map)
                _grid.Children.Add(new Border { CornerRadius = new CornerRadius(3), Margin = new Thickness(1),
                    Child = new TextBlock { TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        MinHeight = progress.Map.Length > 96 ? 13 : 20, FontSize = 12, FontWeight = FontWeights.Bold } });
        }
        for (int i = 0; i < progress.Map.Length; i++)
        {
            var cell = (Border)_grid.Children[i];
            int value = (int)progress.Map[i];
            double peak = progress.Statistics?.Maxima.ElementAtOrDefault(i) ?? 0;
            long start = progress.Statistics?.Starts.ElementAtOrDefault(i) ?? 0;
            long end = progress.Statistics?.Ends.ElementAtOrDefault(i) ?? 0;
            if (cell.Tag is ValueTuple<int,double,long,long> prior && prior == (value,peak,start,end)) continue;
            cell.Tag = (value,peak,start,end);
            cell.Background = Theme.Brush(Colors[value]);
            cell.ToolTip = $"#{i+1}   {labels[value]}";
            if (progress.Statistics is { } stats && stats.Ends.Length > i)
            {
                cell.ToolTip += L.F("\nДиапазон {0:N0} – {1:N0} Б", stats.Starts[i], stats.Ends[i] - 1);
                if (stats.Maxima[i] > 0) cell.ToolTip += L.F("\nМаксимальная задержка {0:N2} мс", stats.Maxima[i]);
            }
            var text = (TextBlock)cell.Child;
            text.Text = Marks[value];
            text.Foreground = Theme.Brush(value == 0 ? "B.TextDim" : Theme.IsLight ? "B.PixelWhite" : "B.PixelBlack");
        }
    }
}

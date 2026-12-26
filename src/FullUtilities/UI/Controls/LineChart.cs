using System.Windows;
using System.Windows.Media;

namespace FullUtilities.UI.Controls;

/// <summary>Простой «бегущий» график последних значений (как в Диспетчере задач).</summary>
public sealed class LineChart : FrameworkElement
{
    private readonly Queue<double> _values = new();
    private static readonly Pen GridPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)), 1));

    public int Capacity { get; set; } = 60;

    /// <summary>Максимум шкалы; 0 — подбирается по данным (для скоростей диска и сети).</summary>
    public double Maximum { get; set; } = 100;

    public Color Color { get; set; } = Color.FromRgb(0x4D, 0xA3, 0xFF);

    public void Push(double value)
    {
        _values.Enqueue(double.IsNaN(value) ? 0 : value);
        while (_values.Count > Capacity) _values.Dequeue();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 4 || h < 4) return;
        var bg = new SolidColorBrush(Color.FromArgb(0x18, Color.R, Color.G, Color.B));
        bg.Freeze();
        dc.DrawRoundedRectangle(bg, new Pen(new SolidColorBrush(Color.FromArgb(0x55, Color.R, Color.G, Color.B)), 1), new Rect(0, 0, w, h), 4, 4);
        for (var i = 1; i < 4; i++) dc.DrawLine(GridPen, new Point(0, h * i / 4), new Point(w, h * i / 4));
        if (_values.Count < 2) return;

        var max = Maximum > 0 ? Maximum : Math.Max(1, _values.Max() * 1.2);
        var step = w / (Capacity - 1);
        var start = w - step * (_values.Count - 1);
        var points = _values.Select((v, i) => new Point(start + i * step, h - Math.Clamp(v / max, 0, 1) * (h - 2) - 1)).ToList();

        var area = new StreamGeometry();
        using (var ctx = area.Open())
        {
            ctx.BeginFigure(new Point(points[0].X, h), true, true);
            foreach (var p in points) ctx.LineTo(p, true, false);
            ctx.LineTo(new Point(points[^1].X, h), true, false);
        }
        area.Freeze();
        var fill = new SolidColorBrush(Color.FromArgb(0x40, Color.R, Color.G, Color.B));
        fill.Freeze();
        dc.DrawGeometry(fill, null, area);

        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(points[0], false, false);
            foreach (var p in points.Skip(1)) ctx.LineTo(p, true, true);
        }
        line.Freeze();
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color), 1.6), line);
    }

    private static Pen Frozen(Pen p)
    {
        p.Freeze();
        return p;
    }
}

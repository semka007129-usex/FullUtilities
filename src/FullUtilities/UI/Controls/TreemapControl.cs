using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FullUtilities.Services;
using FullUtilities.Services.Storage;

namespace FullUtilities.UI.Controls;

/// <summary>
/// Карта занятого места (как в WinDirStat): прямоугольник каждой папки/файла пропорционален
/// размеру. Красный — крупные, жёлтый — средние, зелёный — мелкие. Колесо мыши — масштаб,
/// перетаскивание — перемещение, наведение — путь, щелчок — открыть в проводнике.
/// </summary>
public sealed class TreemapControl : FrameworkElement
{
    private const double MinSplit = 8;     // меньше этого (в пикселях) папка рисуется одним прямоугольником
    private const double MaxZoom = 4000;

    private static readonly Brush Background = Theme.Brush("B.Input");
    private static readonly Brush Small = Frozen(Color.FromRgb(0x2E, 0x9E, 0x4F));
    private static readonly Brush Medium = Frozen(Color.FromRgb(0xD9, 0xA4, 0x1E));
    private static readonly Brush Large = Frozen(Color.FromRgb(0xD9, 0x4A, 0x42));
    private static readonly Brush LabelBrush = Frozen(Color.FromRgb(0x10, 0x10, 0x12));
    private static readonly Pen LeafPen = FrozenPen(0.6);
    private static readonly Pen DirPen = FrozenPen(1.6);
    private static readonly Typeface LabelFace = new((FontFamily)Application.Current.FindResource("F.Text"),
        FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);

    private DirNode? _root;
    private double _zoom = 1;
    private Vector _offset;
    private int _layoutVersion;
    private Size _layoutSize;

    private Point _pressPoint;
    private Vector _pressOffset;
    private bool _pressed, _dragging;

    private readonly Popup _tip;
    private readonly TextBlock _tipText;
    private readonly DispatcherTimer _tipTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private DirNode? _hover;
    private Point _hoverPoint;

    /// <summary>Щелчок левой кнопкой (без перетаскивания).</summary>
    public event Action<DirNode>? NodeClicked;

    /// <summary>Щелчок правой кнопкой.</summary>
    public event Action<DirNode>? NodeRightClicked;

    public TreemapControl()
    {
        ClipToBounds = true;
        Focusable = true;
        Cursor = Cursors.Hand;

        _tipText = new TextBlock { Foreground = Theme.Brush("B.Text"), FontSize = 13.5, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 };
        _tip = new Popup
        {
            PlacementTarget = this,
            Placement = PlacementMode.Relative,
            AllowsTransparency = true,
            IsHitTestVisible = false,
            Child = new Border
            {
                Background = Theme.Brush("B.Popup"),
                BorderBrush = Theme.Brush("B.BorderStrong"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(9, 6, 9, 6),
                Child = _tipText,
            },
        };
        _tipTimer.Tick += (_, _) => { _tipTimer.Stop(); ShowTip(); };
        MouseLeave += (_, _) => { _tipTimer.Stop(); _tip.IsOpen = false; _hover = null; };
    }

    public DirNode? Root
    {
        get => _root;
        set
        {
            _root = value;
            ResetView();
        }
    }

    public void ResetView()
    {
        _zoom = 1;
        _offset = default;
        Refresh();
    }

    /// <summary>Перерисовать после изменения дерева (например, удаления папки).</summary>
    public void Refresh()
    {
        _layoutVersion++;
        InvalidateVisual();
    }

    public void ZoomBy(double factor) => ZoomAt(new Point(ActualWidth / 2, ActualHeight / 2), factor);

    // ---------------- Отрисовка ----------------

    protected override void OnRender(DrawingContext dc)
    {
        var view = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRectangle(Background, null, view);
        if (_root is null || _root.Size <= 0 || view.Width < 2 || view.Height < 2) return;

        if (_layoutSize != view.Size) { _layoutSize = view.Size; _layoutVersion++; }
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        DrawNode(dc, _root, view, view, dpi);
    }

    private void DrawNode(DrawingContext dc, DirNode node, Rect baseRect, Rect view, double dpi)
    {
        var s = ToScreen(baseRect);
        if (!s.IntersectsWith(view) || s.Width < 0.5 || s.Height < 0.5) return;

        if (!CanSplit(node, s))
        {
            dc.DrawRectangle(BrushFor(node), LeafPen, s);
            // Подпись — в видимой части прямоугольника (при сильном приближении он больше окна)
            var visible = Rect.Intersect(s, view);
            if (visible.Width > 70 && visible.Height > 18) DrawLabel(dc, node, visible, dpi);
            return;
        }

        var rects = Layout(node, baseRect);
        for (var i = 0; i < node.Children.Count; i++)
            if (!rects[i].IsEmpty) DrawNode(dc, node.Children[i], rects[i], view, dpi);
        dc.DrawRectangle(null, DirPen, s);
    }

    private static bool CanSplit(DirNode node, Rect screen) =>
        node.IsDir && node.Children.Count > 0 && screen.Width >= MinSplit && screen.Height >= MinSplit;

    private void DrawLabel(DrawingContext dc, DirNode node, Rect s, double dpi)
    {
        var text = new FormattedText(node.Name + "\n" + Format.Size(node.Size), CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, LabelFace, 12.5, LabelBrush, dpi)
        {
            MaxTextWidth = Math.Max(1, s.Width - 8),
            MaxTextHeight = Math.Max(1, s.Height - 4),
            Trimming = TextTrimming.CharacterEllipsis,
        };
        dc.DrawText(text, new Point(s.X + 4, s.Y + 2));
    }

    private Brush BrushFor(DirNode node)
    {
        var ratio = (double)node.Size / Math.Max(1, _root!.Size);
        return ratio >= 0.01 ? Large : ratio >= 0.001 ? Medium : Small;
    }

    private Rect ToScreen(Rect r) =>
        new(r.X * _zoom - _offset.X, r.Y * _zoom - _offset.Y, r.Width * _zoom, r.Height * _zoom);

    private Rect[] Layout(DirNode node, Rect rect)
    {
        if (node.LayoutVersion == _layoutVersion && node.LayoutRects is { } cached && cached.Length == node.Children.Count)
            return cached;
        var rects = Squarify(node.Children, rect);
        node.LayoutRects = rects;
        node.LayoutVersion = _layoutVersion;
        return rects;
    }

    /// <summary>Алгоритм «squarified treemap»: прямоугольники, близкие к квадратам.</summary>
    private static Rect[] Squarify(List<DirNode> items, Rect r)
    {
        var result = new Rect[items.Count];
        for (var k = 0; k < result.Length; k++) result[k] = Rect.Empty;

        var idx = Enumerable.Range(0, items.Count).Where(i => items[i].Size > 0).ToList(); // уже по убыванию
        double total = idx.Sum(i => (double)items[i].Size);
        if (total <= 0 || r.Width <= 0 || r.Height <= 0) return result;
        var scale = r.Width * r.Height / total;

        var rem = r;
        var start = 0;
        while (start < idx.Count)
        {
            var side = Math.Min(rem.Width, rem.Height);
            if (side <= 0) break;
            double rowSum = 0, rowMin = double.MaxValue, rowMax = 0, worst = double.MaxValue;
            var end = start;
            while (end < idx.Count)
            {
                var a = items[idx[end]].Size * scale;
                var sum = rowSum + a;
                var min = Math.Min(rowMin, a);
                var max = Math.Max(rowMax, a);
                var w = Math.Max(side * side * max / (sum * sum), sum * sum / (side * side * min));
                if (end > start && w > worst) break;
                worst = w; rowSum = sum; rowMin = min; rowMax = max;
                end++;
            }

            var thickness = rowSum / side;
            if (rem.Width >= rem.Height)
            {
                var y = rem.Y;
                for (var k = start; k < end; k++)
                {
                    var h = items[idx[k]].Size * scale / thickness;
                    result[idx[k]] = new Rect(rem.X, y, thickness, h);
                    y += h;
                }
                rem = new Rect(rem.X + thickness, rem.Y, Math.Max(0, rem.Width - thickness), rem.Height);
            }
            else
            {
                var x = rem.X;
                for (var k = start; k < end; k++)
                {
                    var w = items[idx[k]].Size * scale / thickness;
                    result[idx[k]] = new Rect(x, rem.Y, w, thickness);
                    x += w;
                }
                rem = new Rect(rem.X, rem.Y + thickness, rem.Width, Math.Max(0, rem.Height - thickness));
            }
            start = end;
        }
        return result;
    }

    // ---------------- Поиск элемента под курсором ----------------

    public DirNode? NodeAt(Point p)
    {
        if (_root is null || _root.Size <= 0) return null;
        var node = _root;
        var rect = new Rect(0, 0, ActualWidth, ActualHeight);
        while (true)
        {
            var s = ToScreen(rect);
            if (!CanSplit(node, s)) return node;
            var rects = Layout(node, rect);
            var found = false;
            for (var i = 0; i < node.Children.Count; i++)
            {
                if (rects[i].IsEmpty || !ToScreen(rects[i]).Contains(p)) continue;
                node = node.Children[i];
                rect = rects[i];
                found = true;
                break;
            }
            if (!found) return node;
        }
    }

    // ---------------- Мышь ----------------

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ZoomAt(e.GetPosition(this), e.Delta > 0 ? 1.25 : 0.8);
        e.Handled = true;
    }

    private void ZoomAt(Point at, double factor)
    {
        var newZoom = Math.Clamp(_zoom * factor, 1, MaxZoom);
        var k = newZoom / _zoom;
        _offset = new Vector((at.X + _offset.X) * k - at.X, (at.Y + _offset.Y) * k - at.Y);
        _zoom = newZoom;
        ClampOffset();
        _tip.IsOpen = false;
        InvalidateVisual();
    }

    private void ClampOffset()
    {
        var maxX = Math.Max(0, ActualWidth * _zoom - ActualWidth);
        var maxY = Math.Max(0, ActualHeight * _zoom - ActualHeight);
        _offset = new Vector(Math.Clamp(_offset.X, 0, maxX), Math.Clamp(_offset.Y, 0, maxY));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        _pressed = true;
        _dragging = false;
        _pressPoint = e.GetPosition(this);
        _pressOffset = _offset;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_pressed)
        {
            var d = p - _pressPoint;
            if (!_dragging && d.Length > 4)
            {
                _dragging = true;
                Cursor = Cursors.SizeAll;
                _tip.IsOpen = false;
            }
            if (_dragging)
            {
                _offset = _pressOffset - d;
                ClampOffset();
                InvalidateVisual();
                return;
            }
        }

        var node = NodeAt(p);
        if (node != _hover)
        {
            _hover = node;
            _tip.IsOpen = false;
            _tipTimer.Stop();
            if (node is not null) _tipTimer.Start();
        }
        _hoverPoint = p;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var wasDragging = _dragging;
        _pressed = false;
        _dragging = false;
        Cursor = Cursors.Hand;
        ReleaseMouseCapture();
        if (!wasDragging && NodeAt(e.GetPosition(this)) is { } node) NodeClicked?.Invoke(node);
        e.Handled = true;
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        _tip.IsOpen = false;
        if (NodeAt(e.GetPosition(this)) is { } node) NodeRightClicked?.Invoke(node);
        e.Handled = true;
    }

    private void ShowTip()
    {
        if (_hover is null || _pressed) return;
        var kind = _hover.IsAggregate ? L.T("Мелкие файлы папки") : _hover.IsDir ? L.T("Папка") : L.T("Файл");
        var percent = _root is { Size: > 0 } ? 100.0 * _hover.Size / _root.Size : 0;
        _tipText.Text = L.F("{0}\n{1} · {2} · {3:0.##}% занятого места", _hover.FullPath, kind, Format.Size(_hover.Size), percent);
        _tip.HorizontalOffset = _hoverPoint.X + 16;
        _tip.VerticalOffset = _hoverPoint.Y + 18;
        _tip.IsOpen = true;
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Pen FrozenPen(double thickness)
    {
        var p = new Pen(Brushes.Black, thickness);
        p.Freeze();
        return p;
    }
}

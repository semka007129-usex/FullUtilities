using System.Windows;
using System.Windows.Media;
using FullUtilities.UI;

namespace FullUtilities.Modules.Diagnostics;

internal enum ScreenTest { Black, White, Red, Green, Blue, Uniform, Steps, Gradient, Contrast, Geometry, Bars, Lines }

/// <summary>Один рисунок для миниатюры и полноэкранного теста. Смена только по команде пользователя.</summary>
internal sealed class DisplayPattern(ScreenTest test, IReadOnlyList<DisplayPattern.Mark>? marks = null) : FrameworkElement
{
    internal sealed record Mark(ScreenTest Test, int X, int Y, int Width, int Height);
    internal ScreenTest Test { get; set; } = test;
    internal bool ShowGrid { get; set; }
    internal bool ShowMarks { get; set; } = true;
    internal static string Keys => L.T("← →, пробел или щелчок — смена. Esc или ПКМ — выход. F1 — помощь. G — сетка. Shift + щелчок — отметка. M — скрыть отметки. Backspace — отменить последнюю.");

    internal static string Title(ScreenTest value) => value switch
    {
        ScreenTest.Black => L.T("Чёрный"), ScreenTest.White => L.T("Белый"),
        ScreenTest.Red => L.T("Красный"), ScreenTest.Green => L.T("Зелёный"), ScreenTest.Blue => L.T("Синий"),
        ScreenTest.Uniform => L.T("Равномерность"), ScreenTest.Steps => L.T("Градации"),
        ScreenTest.Gradient => L.T("Градиенты"), ScreenTest.Contrast => L.T("Контраст"),
        ScreenTest.Geometry => L.T("Геометрия"), ScreenTest.Bars => L.T("Цветные полосы"),
        ScreenTest.Lines => L.T("Чёткость"), _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    internal static string Hint(ScreenTest value) => value switch
    {
        ScreenTest.Black => L.T("В затемнённой комнате ищите яркие точки и засветы по краям."),
        ScreenTest.White => L.T("Ищите тёмные точки и участки с цветным оттенком."),
        ScreenTest.Uniform => L.T("Сравните яркость и оттенок серого в центре и по углам."),
        ScreenTest.Steps => L.T("Проверьте, различимы ли соседние ступени серого от 0 до 255."),
        ScreenTest.Gradient => L.T("Переходы должны быть плавными, без резких полос или скачков оттенка."),
        ScreenTest.Contrast => L.T("Слева направо контраст квадратов растёт. Сравните детали в тенях и светах."),
        ScreenTest.Geometry => L.T("Проверьте форму круга, прямые линии и видимость рамки по краям."),
        ScreenTest.Bars => L.T("Оцените границы и чистоту цветов. Точная калибровка требует колориметра."),
        ScreenTest.Lines => L.T("При родном разрешении тонкие вертикальные и горизонтальные линии должны различаться."),
        _ => L.T("Ищите точки другого цвета. Сравните то же место на остальных заливках.")
    };

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var black = Theme.Brush("B.PixelBlack");
        var white = Theme.Brush("B.PixelWhite");
        var red = Theme.Brush("B.PixelRed");
        var green = Theme.Brush("B.PixelGreen");
        var blue = Theme.Brush("B.PixelBlue");
        var dpi = VisualTreeHelper.GetDpi(this);
        double px = 1 / dpi.DpiScaleX;
        void Area(Brush b, double x, double y, double width, double height) =>
            dc.DrawRectangle(b, null, new Rect(x, y, width, height));
        void Solid(Brush b) => Area(b, 0, 0, w, h);
        // Значения стимулов задаются кодами каналов, одинаковыми для обеих тем.
        static Brush Gray(byte code) => new SolidColorBrush(Color.FromRgb(code, code, code));
        void GridLines(Pen pen)
        {
            double cell = Math.Min(w, h) / 8;
            for (double x = w / 2 % cell; x < w; x += cell) dc.DrawLine(pen, new(x,0), new(x,h));
            for (double y = h / 2 % cell; y < h; y += cell) dc.DrawLine(pen, new(0,y), new(w,y));
        }
        switch (Test)
        {
            case ScreenTest.Black: Solid(black); break;
            case ScreenTest.White: Solid(white); break;
            case ScreenTest.Red: Solid(red); break;
            case ScreenTest.Green: Solid(green); break;
            case ScreenTest.Blue: Solid(blue); break;
            case ScreenTest.Uniform: Solid(Gray(128)); break;
            case ScreenTest.Steps:
                for (int i = 0; i < 16; i++)
                    Area(Gray((byte)(i*17)), w*i/16, 0, w/16 + px, h);
                break;
            case ScreenTest.Gradient:
                Brush[] channels = [white,red,green,blue];
                for (int i = 0; i < channels.Length; i++)
                    Area(new LinearGradientBrush(((SolidColorBrush)black).Color, ((SolidColorBrush)channels[i]).Color, 0),
                        0, h*i/4, w, h/4 + px);
                break;
            case ScreenTest.Contrast:
                Solid(black);
                Area(white, 0, h/2, w, h/2);
                int[] levels = [2,4,8,12,16,24,32,48];
                for (int i = 0; i < levels.Length; i++)
                {
                    var size = Math.Min(w/10, h/3);
                    var left = (i + 0.5)*w/8 - size/2;
                    Area(Gray((byte)levels[i]), left, h/4 - size/2, size, size);
                    Area(Gray((byte)(255-levels[i])), left, h*3/4 - size/2, size, size);
                }
                break;
            case ScreenTest.Geometry:
                Solid(black);
                GridLines(new Pen(Gray(130), px));
                var outline = new Pen(white, Math.Max(px, Math.Min(w,h)/420));
                var radius = Math.Min(w,h)*0.45;
                dc.DrawEllipse(null, outline, new(w/2,h/2), radius, radius);
                dc.DrawRectangle(null, outline, new Rect(1,1,Math.Max(0,w-2), Math.Max(0,h-2)));
                break;
            case ScreenTest.Bars:
                Brush[] bars = [white, new SolidColorBrush(Color.FromRgb(255,255,0)),
                    new SolidColorBrush(Color.FromRgb(0,255,255)), green,
                    new SolidColorBrush(Color.FromRgb(255,0,255)), red, blue, black];
                for (int i = 0; i < bars.Length; i++) Area(bars[i], w*i/8, 0, w/8 + px, h);
                break;
            case ScreenTest.Lines:
                Solid(black);
                for (double x = 0; x < w/2; x += 2*px) Area(white, x, 0, px, h);
                for (double y = 0; y < h; y += 2*px) Area(white, w/2, y, w/2, px);
                break;
        }
        if (ShowGrid)
        {
            GridLines(new Pen(black, 2.5*px));
            GridLines(new Pen(white, px));
        }
        if (ShowMarks && marks != null)
            foreach (var mark in marks)
            {
                var point = new Point((mark.X + 0.5)*w/mark.Width, (mark.Y + 0.5)*h/mark.Height);
                dc.DrawEllipse(null, new Pen(black, 4), point, 10, 10);
                dc.DrawEllipse(null, new Pen(white, 2), point, 10, 10);
            }
    }
}

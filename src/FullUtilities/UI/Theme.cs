using System.Windows;
using System.Windows.Media;

namespace FullUtilities.UI;

/// <summary>
/// Тема оформления (тёмная по умолчанию или светлая). Стили ссылаются на цвета через StaticResource,
/// поэтому тема применяется один раз при запуске, до создания окон, а смена темы перезапускает программу.
/// </summary>
public static class Theme
{
    public const string Dark = "dark";
    public const string Light = "light";

    public static string Current { get; private set; } = Dark;

    public static bool IsLight => Current == Light;

    /// <summary>Заменяет цвета C.* и кисти B.* во всех словарях ресурсов приложения значениями светлой палитры.</summary>
    public static void Apply(string? theme)
    {
        Current = theme == Light ? Light : Dark;
        if (Current == Dark) return; // Colors.xaml — уже тёмная палитра

        var palette = new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/ColorsLight.xaml") };
        var colors = palette.Keys.OfType<string>().ToDictionary(k => k, k => (Color)palette[k]);
        foreach (var dict in All(Application.Current.Resources))
        {
            var own = dict.Keys.OfType<string>().ToHashSet();
            foreach (var (key, color) in colors)
            {
                if (own.Contains(key)) dict[key] = color;
                var brushKey = "B." + key[2..];
                if (own.Contains(brushKey))
                {
                    var brush = new SolidColorBrush(color);
                    brush.Freeze();
                    dict[brushKey] = brush;
                }
            }
        }
    }

    /// <summary>
    /// Заголовок и рамка окна Windows: тёмный режим заголовка (Windows 10 20H1+ и 11),
    /// в Windows 11 — точные цвета заголовка, его текста и рамки из палитры.
    /// </summary>
    public static void ApplyWindowFrame(Window window)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        int dark = IsLight ? 0 : 1;
        if (Services.Native.DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)) != 0)    // DWMWA_USE_IMMERSIVE_DARK_MODE
            Services.Native.DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int));         // то же в ранних сборках Windows 10
        int caption = ColorRef(Color("C.TitleBar"));
        int text = ColorRef(Color("C.TopBarText"));
        int border = ColorRef(Color("C.TopBarBorder"));
        Services.Native.DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));  // DWMWA_CAPTION_COLOR
        Services.Native.DwmSetWindowAttribute(hwnd, 36, ref text, sizeof(int));     // DWMWA_TEXT_COLOR
        Services.Native.DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int));   // DWMWA_BORDER_COLOR
    }

    private static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16); // COLORREF 0x00BBGGRR

    /// <summary>Цвет из текущей палитры (для кода, рисующего без XAML).</summary>
    public static Color Color(string key) => (Color)Application.Current.FindResource(key);

    public static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);

    private static IEnumerable<ResourceDictionary> All(ResourceDictionary root)
    {
        yield return root;
        foreach (var merged in root.MergedDictionaries)
            foreach (var d in All(merged))
                yield return d;
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FullUtilities.Services;

namespace FullUtilities.UI;

/// <summary>Окно «Помощь → О программе»: сведения о программе, авторские права и лицензионное соглашение.</summary>
public sealed class AboutProgramPanel : ScrollViewer
{
    private readonly ResourceDictionary _res = Application.Current.Resources;

    public AboutProgramPanel(IAppHost host, double maxHeight)
    {
        MaxHeight = maxHeight;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        var root = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        Content = root;

        // Шапка: логотип, название, версия и знак авторского права
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        head.Children.Add(new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/app.png")), Width = 56, Height = 56, Margin = new Thickness(0, 0, 14, 0) });
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "FullUtilities", FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brush("B.Text") });
        titles.Children.Add(new TextBlock { Text = L.T("Многофункциональная утилита для Windows"), FontSize = 14, Foreground = Brush("B.TextDim"), Margin = new Thickness(0, 2, 0, 0) });
        titles.Children.Add(new TextBlock { Text = Core.LicenseText.Copyright, FontSize = 14, Foreground = Brush("B.Accent"), Margin = new Thickness(0, 4, 0, 0), Tag = L.NoTranslate });
        head.Children.Add(titles);
        root.Children.Add(head);

        // Сведения
        var version = typeof(AboutProgramPanel).Assembly.GetName().Version?.ToString(3);
        var info = new Grid();
        info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        info.ColumnDefinitions.Add(new ColumnDefinition());
        var rows = new (string Key, string Value)[]
        {
            (L.T("Версия"), version ?? ""),
            (L.T("Диагностика ПК"), L.T("Накопители, процессор, видеокарты, память и мониторы")),
            (L.T("Правообладатель"), Core.LicenseText.Owner),
            (L.T("Лицензия"), L.T("Бесплатная, только для личного некоммерческого использования")),
            (L.T("Система"), "Windows 10 / 11 (x64)"),
            (L.T("Платформа"), ".NET 10 · WPF"),
            (L.T("Языки интерфейса"), L.T("русский, английский")),
            (L.T("Папка программы"), SelfManager.AppDir),
            (L.T("Настройки и журналы"), AppSettings.DataDir),
        };
        for (var i = 0; i < rows.Length; i++)
        {
            info.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new TextBlock { Text = rows[i].Key, Foreground = Brush("B.TextMuted"), Margin = new Thickness(0, 3, 12, 3) };
            var v = new TextBlock { Text = rows[i].Value, Foreground = Brush("B.Text"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3), Tag = L.NoTranslate };
            Grid.SetRow(k, i);
            Grid.SetRow(v, i);
            Grid.SetColumn(v, 1);
            info.Children.Add(k);
            info.Children.Add(v);
        }
        root.Children.Add(Card(info));

        // Кратко: что можно и что нельзя
        var summary = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        summary.ColumnDefinitions.Add(new ColumnDefinition());
        summary.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        summary.ColumnDefinitions.Add(new ColumnDefinition());
        var allowed = Core.LicenseText.Sections[2];
        var denied = Core.LicenseText.Sections[3];
        summary.Children.Add(Card(ShortList(L.T("Можно"), "", "B.Success",
            allowed.Bullets!)));
        var no = Card(ShortList(L.T("Нельзя без разрешения правообладателя"), "", "B.Danger",
        [
            L.T("Использовать в коммерческих целях"),
            L.T("Продавать и распространять за деньги"),
            L.T("Передавать и публиковать копии программы"),
            L.T("Изменять, декомпилировать и переписывать код — вручную или с помощью ИИ"),
            L.T("Выдавать программу за свою"),
        ]));
        Grid.SetColumn(no, 2);
        summary.Children.Add(no);
        root.Children.Add(summary);

        // Полный текст соглашения
        var full = new StackPanel();
        full.Children.Add(new TextBlock { Text = Core.LicenseText.Title, FontSize = 16.5, FontWeight = FontWeights.SemiBold, Foreground = Brush("B.Text"), Tag = L.NoTranslate });
        foreach (var s in Core.LicenseText.Sections)
        {
            full.Children.Add(new TextBlock { Text = s.Title, FontWeight = FontWeights.SemiBold, Foreground = Brush("B.Text"), Margin = new Thickness(0, 14, 0, 4), Tag = L.NoTranslate });
            foreach (var p in s.Paragraphs) full.Children.Add(Para(p));
            if (s.Bullets is { } bullets)
                foreach (var b in bullets) full.Children.Add(Bullet(b));
        }
        full.Children.Add(new TextBlock
        {
            Text = Core.LicenseText.Acceptance, TextWrapping = TextWrapping.Wrap, FontStyle = FontStyles.Italic,
            Foreground = Brush("B.TextDim"), Margin = new Thickness(0, 16, 0, 0), Tag = L.NoTranslate,
        });
        var copy = new Button
        {
            Style = (Style)_res["GhostButton"], Content = L.T("Копировать текст соглашения"),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(14, 6, 14, 6),
        };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(Core.LicenseText.ToPlainText()); host.SetStatus(L.T("Текст лицензионного соглашения скопирован")); } catch { }
        };
        full.Children.Add(copy);
        using (var license = new System.IO.StreamReader(Application.GetResourceStream(
            new Uri("pack://application:,,,/Assets/Fonts/OFL.txt")).Stream))
        {
            full.Children.Add(new TextBlock { Text = "Golos Text · SIL Open Font License 1.1",
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,20,0,6) });
            full.Children.Add(Para(license.ReadToEnd()));
        }
        var fullCard = Card(full);
        fullCard.Margin = new Thickness(0, 12, 0, 0);
        root.Children.Add(fullCard);
    }

    private Brush Brush(string key) => (Brush)_res[key];

    private Border Card(UIElement child) => new() { Style = (Style)_res["Card"], Padding = new Thickness(16, 12, 16, 14), Child = child };

    private StackPanel ShortList(string title, string glyph, string brush, string[] items)
    {
        var p = new StackPanel();
        p.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Foreground = Brush(brush), Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap });
        foreach (var item in items)
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)_res["F.Icons"], FontSize = 12, Foreground = Brush(brush), Margin = new Thickness(0, 3, 0, 0) });
            var t = new TextBlock { Text = item, TextWrapping = TextWrapping.Wrap, Foreground = Brush("B.Text"), Tag = L.NoTranslate };
            Grid.SetColumn(t, 1);
            row.Children.Add(t);
            p.Children.Add(row);
        }
        return p;
    }

    private TextBlock Para(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brush("B.TextDim"), LineHeight = 19, Margin = new Thickness(0, 2, 0, 2), Tag = L.NoTranslate,
    };

    private Grid Bullet(string text)
    {
        var row = new Grid { Margin = new Thickness(0, 3, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(new TextBlock { Text = "•", Foreground = Brush("B.Accent") });
        var t = Para(text);
        t.Margin = new Thickness(0);
        Grid.SetColumn(t, 1);
        row.Children.Add(t);
        return row;
    }
}

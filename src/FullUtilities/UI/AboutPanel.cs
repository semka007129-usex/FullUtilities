using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using FullUtilities.Services;

namespace FullUtilities.UI;

/// <summary>Окно «Помощь → О разработчике»: контакты автора программы.</summary>
public sealed class AboutPanel : StackPanel
{
    // Контакты разработчика (меняются здесь)
    public const string Telegram = "@mrsemkaz";
    public const string TelegramUrl = "https://t.me/mrsemkaz";
    public const string Discord = "mrsemkaz";
    public const string Email = "semka007129@gmail.com";

    // Упрощённые значки мессенджеров (24×24)
    private const string TelegramIcon = "M20.7 4.4 2.9 11.3c-1.2.5-1.2 1.2-.2 1.5l4.6 1.4 1.8 5.4c.2.6.4.8.9.8.4 0 .6-.2.9-.5l2.2-2.2 4.7 3.5c.9.5 1.5.2 1.7-.8L22.6 6c.3-1.3-.5-1.9-1.9-1.6zM9.2 14.1l9-5.7c.4-.3.8-.1.5.2l-7.6 6.9-.3 3.2-1.6-4.6z";
    private const string DiscordIcon = "M19.3 5.3A16.4 16.4 0 0 0 15.3 4l-.5 1a15 15 0 0 0-5.6 0L8.7 4a16.4 16.4 0 0 0-4 1.3C2.2 9.1 1.5 12.8 1.9 16.4a16.6 16.6 0 0 0 4.9 2.5l1-1.6a10.6 10.6 0 0 1-1.6-.8l.4-.3a11.8 11.8 0 0 0 10.8 0l.4.3c-.5.3-1 .6-1.6.8l1 1.6a16.5 16.5 0 0 0 4.9-2.5c.4-4.2-.7-7.8-2.8-11.1zM8.7 14.2c-1 0-1.9-.9-1.9-2.1s.8-2.1 1.9-2.1 1.9.9 1.9 2.1-.8 2.1-1.9 2.1zm6.6 0c-1 0-1.9-.9-1.9-2.1s.8-2.1 1.9-2.1 1.9.9 1.9 2.1-.8 2.1-1.9 2.1z";

    private readonly IAppHost _host;

    public AboutPanel(IAppHost host)
    {
        _host = host;
        var res = Application.Current.Resources;

        // Шапка: логотип и версия
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        head.Children.Add(new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Assets/app.png")),
            Width = 52, Height = 52, Margin = new Thickness(0, 0, 14, 0),
        });
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "FullUtilities", FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = (Brush)res["B.Text"] });
        titles.Children.Add(new TextBlock
        {
            Text = L.F("Версия {0} · многофункциональная утилита для Windows", typeof(AboutPanel).Assembly.GetName().Version?.ToString(3)),
            Foreground = (Brush)res["B.TextDim"], FontSize = 14, Margin = new Thickness(0, 2, 0, 0),
        });
        head.Children.Add(titles);
        Children.Add(head);

        Children.Add(new TextBlock
        {
            Text = L.T("Обращайтесь ко мне по любым вопросам, за помощью с программой или с предложениями по её улучшению:"),
            TextWrapping = TextWrapping.Wrap, Foreground = (Brush)res["B.Text"], Margin = new Thickness(0, 0, 0, 10),
        });

        var card = new StackPanel();
        card.Children.Add(Contact(PathIcon(TelegramIcon), Color.FromRgb(0x2A, 0xAB, 0xEE), "Telegram", Telegram, L.T("Открыть чат"),
            () => Open(TelegramUrl)));
        card.Children.Add(Contact(PathIcon(DiscordIcon), Color.FromRgb(0x58, 0x65, 0xF2), "Discord", Discord, L.T("Скопировать ник"),
            () => Copy(Discord, L.T("Ник Discord скопирован — добавьте его в друзья в Discord"))));
        card.Children.Add(Contact(GlyphIcon(""), Color.FromRgb(0xEA, 0x43, 0x35), L.T("Почта"), Email, L.T("Написать письмо"),
            () => Open("mailto:" + Email)));
        Children.Add(new Border { Style = (Style)res["Card"], Padding = new Thickness(4), Child = card });

        Children.Add(new TextBlock
        {
            Text = L.T("Программа создана с помощью инструмента Claude Code."),
            FontSize = 13, Foreground = (Brush)res["B.TextMuted"], Margin = new Thickness(2, 14, 0, 0),
        });
    }

    private UIElement Contact(UIElement icon, Color color, string network, string value, string action, Action onClick)
    {
        var res = Application.Current.Resources;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var badge = new Grid { Width = 38, Height = 38, Margin = new Thickness(0, 0, 14, 0) };
        badge.Children.Add(new Ellipse { Fill = new SolidColorBrush(color) });
        badge.Children.Add(icon);
        grid.Children.Add(badge);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = network, FontSize = 13.5, Foreground = (Brush)res["B.TextMuted"] });
        text.Children.Add(new TextBlock { Text = value, FontSize = 15.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)res["B.Text"], Tag = L.NoTranslate });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var hint = new TextBlock { Text = action, FontSize = 13.5, Foreground = (Brush)res["B.Accent"], VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(hint, 2);
        grid.Children.Add(hint);

        var button = new Button { Style = (Style)res["PanelRowButton"], Content = grid, Padding = new Thickness(12, 9, 14, 9) };
        button.Click += (_, _) => onClick();
        return button;
    }

    private static UIElement PathIcon(string data) => new System.Windows.Shapes.Path
    {
        Data = Geometry.Parse(data),
        Fill = Brushes.White,
        Stretch = Stretch.Uniform,
        Width = 20, Height = 20,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static UIElement GlyphIcon(string glyph) => new TextBlock
    {
        Text = glyph,
        FontFamily = (FontFamily)Application.Current.Resources["F.Icons"],
        FontSize = 17,
        Foreground = Brushes.White,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { _host.SetStatus(url); }
    }

    private void Copy(string text, string status)
    {
        try { Clipboard.SetText(text); _host.SetStatus(status); } catch { }
    }
}

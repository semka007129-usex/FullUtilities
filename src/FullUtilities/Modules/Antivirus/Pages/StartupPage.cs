using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FullUtilities.Core;
using FullUtilities.UI;

namespace FullUtilities.Modules.Antivirus.Pages;

/// <summary>Антивирус → «Автозагрузка»: программы, запускающиеся вместе с Windows.</summary>
public sealed class StartupPage : Grid, IRefreshableView
{
    private readonly StartupListView _list;

    public StartupPage(IAppHost host)
    {
        Margin = new Thickness(24, 14, 16, 14);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        header.Children.Add(new TextBlock
        {
            Text = L.T("Автозагрузка"), FontSize = 24, FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.FindResource("B.Text"),
        });
        header.Children.Add(new TextBlock
        {
            Text = L.T("Программы, которые запускаются вместе с Windows. Отключите лишние — компьютер будет включаться быстрее. Неизвестные программы в автозагрузке — частый признак вирусов."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
            Foreground = (Brush)Application.Current.FindResource("B.TextDim"),
        });
        Children.Add(header);

        _list = new StartupListView(host);
        SetRow(_list, 1);
        Children.Add(_list);
    }

    public Task RefreshAsync() => _list.RefreshAsync();
}

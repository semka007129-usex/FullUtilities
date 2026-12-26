using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using FullUtilities.Core;
using FullUtilities.Modules.Antivirus.Pages;

namespace FullUtilities.Modules.Antivirus;

/// <summary>
/// Раздел «Антивирус»: главная страница и внутренние страницы (карантин, другие антивирусы,
/// информация о вирусах). Новая страница — UserControl в Pages/ + вызов <see cref="Open"/>.
/// </summary>
public partial class AntivirusView : UserControl, IRefreshableView
{
    private readonly IAppHost _host;
    private readonly HomePage _home;

    public AntivirusView(IAppHost host)
    {
        _host = host;
        InitializeComponent();
        _home = new HomePage(host, this);
        Show(_home, isHome: true);
    }

    /// <summary>Открывает внутреннюю страницу антивируса.</summary>
    public async void Open(FrameworkElement page)
    {
        Show(page, isHome: false);
        if (page is IRefreshableView r) await r.RefreshAsync();
    }

    public async void GoHome()
    {
        Show(_home, isHome: true);
        await _home.RefreshAsync();
    }

    private void Show(FrameworkElement page, bool isHome)
    {
        BackButton.Visibility = isHome ? Visibility.Collapsed : Visibility.Visible;
        page.Opacity = 0;
        PageHost.Content = page;
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
    }

    public Task RefreshAsync() => PageHost.Content is IRefreshableView r ? r.RefreshAsync() : Task.CompletedTask;

    private void Back_Click(object sender, RoutedEventArgs e) => GoHome();
}

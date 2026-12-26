using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FullUtilities.Core;
using FullUtilities.Modules.Apps;
using FullUtilities.Services;
using FullUtilities.Services.Security;

namespace FullUtilities.Modules.Antivirus.Pages;

/// <summary>Страница «Другие антивирусы на ПК». Удаление идёт через обычный механизм удаления программ.</summary>
public partial class OtherAntivirusPage : UserControl, IRefreshableView
{
    private readonly IAppHost _host;

    public OtherAntivirusPage(IAppHost host)
    {
        _host = host;
        InitializeComponent();
    }

    public async Task RefreshAsync()
    {
        Loading.Visibility = Visibility.Visible;
        var items = await AntivirusProducts.LoadAsync();
        List.ItemsSource = items;
        Loading.Visibility = Visibility.Collapsed;
        EmptyState.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = L.T("Найдено: ") + Format.Plural(items.Count, L.T("антивирус"), L.T("антивируса"), L.T("антивирусов"));
        _host.SetStatus(L.T("Готово"));
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not AntivirusProduct p || _host.Overlay.IsBusy) return;
        if (!p.Installed)
        {
            _host.SetStatus(L.F("«{0}» уже удалён с ПК — удалять нечего", p.Name));
            return;
        }
        if (p.Uninstall is null)
        {
            _host.SetStatus(L.F("Для «{0}» не найден деинсталлятор — удалите его через средство удаления от разработчика", p.Name));
            return;
        }
        if (await AppUninstallFlow.RunAsync(new InstalledApp(p.Uninstall), _host.Overlay))
            await RefreshAsync();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not AntivirusProduct p) return;
        var dir = p.Uninstall?.ResolveInstallDir() ?? (p.ExePath is null ? null : Path.GetDirectoryName(p.ExePath));
        if (!ShellHelper.Open(dir)) _host.SetStatus(L.F("Папка «{0}» не найдена", p.Name));
    }

    private void List_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        UI.ListHelpers.SelectItemUnderMouse(e);
    }

    private void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (List.SelectedItem is null) e.Handled = true;
    }
}

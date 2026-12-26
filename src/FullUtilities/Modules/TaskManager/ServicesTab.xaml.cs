using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FullUtilities.Core;
using FullUtilities.Services.SystemInfo;
using FullUtilities.UI;

namespace FullUtilities.Modules.TaskManager;

/// <summary>Вкладка «Службы».</summary>
public partial class ServicesTab : UserControl, IRefreshableView
{
    private readonly IAppHost _host;
    private readonly SearchController _search;
    private List<ServiceInfo> _items = [];

    public ServicesTab(IAppHost host)
    {
        _host = host;
        InitializeComponent();
        _search = new SearchController(SearchBox, List, MatchText, () => _items);
    }

    public async Task RefreshAsync()
    {
        Loading.Visibility = Visibility.Visible;
        var selected = (List.SelectedItem as ServiceInfo)?.Name;
        _items = await SystemActions.ServicesAsync();
        List.ItemsSource = _items;
        if (selected is not null) List.SelectedItem = _items.FirstOrDefault(s => s.Name == selected);
        Loading.Visibility = Visibility.Collapsed;
        CountText.Text = L.F("Служб: {0} · выполняется: {1}", _items.Count, _items.Count(s => s.State == "Running"));
        _search.Apply();
    }

    private void List_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) => ListHelpers.SelectItemUnderMouse(e);

    private void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (List.SelectedItem is null) e.Handled = true;
    }

    private async void Action_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not ServiceInfo s || _host.Overlay.IsBusy) return;
        var action = (string)((MenuItem)sender).Tag;

        // Остановка и отключение могут нарушить работу Windows — спрашиваем
        if (action is "stop" or "disabled" or "restart")
        {
            var title = action switch
            {
                "stop" => L.F("Остановить службу «{0}»?", s.DisplayName),
                "restart" => L.F("Перезапустить службу «{0}»?", s.DisplayName),
                _ => L.F("Отключить службу «{0}»?", s.DisplayName),
            };
            var ok = await _host.Overlay.ConfirmAsync(title,
                L.T("Некоторые службы нужны для работы Windows и программ. Меняйте их, только если понимаете, за что отвечает служба.") +
                (string.IsNullOrWhiteSpace(s.Description) ? "" : "\n\n" + s.Description),
                L.T("Продолжить"), danger: action != "restart");
            if (!ok) return;
            _host.Overlay.Hide();
        }

        _host.SetStatus(L.F("Служба «{0}»: выполняется команда…", s.DisplayName));
        string? error;
        if (action == "restart")
        {
            error = await SystemActions.ServiceCommandAsync(s.Name, "stop");
            if (error is null)
            {
                await SystemActions.WaitServiceStateAsync(s.Name, "STOPPED", TimeSpan.FromSeconds(20));
                error = await SystemActions.ServiceCommandAsync(s.Name, "start");
            }
        }
        else error = await SystemActions.ServiceCommandAsync(s.Name, action);

        _host.SetStatus(error is null ? L.F("Служба «{0}»: готово", s.DisplayName) : L.F("Служба «{0}»: {1}", s.DisplayName, error));
        await Task.Delay(800);
        await RefreshAsync();
    }

    private void OpenConsole_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("services.msc") { UseShellExecute = true }); } catch { }
    }
}

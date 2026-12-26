using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FullUtilities.Core;
using FullUtilities.Services;
using FullUtilities.Services.Security;

namespace FullUtilities.Modules.Antivirus.Pages;

/// <summary>Страница «Карантин».</summary>
public partial class QuarantinePage : UserControl, IRefreshableView
{
    private readonly IAppHost _host;

    public QuarantinePage(IAppHost host)
    {
        _host = host;
        InitializeComponent();
    }

    public Task RefreshAsync()
    {
        var items = QuarantineService.Load().OrderByDescending(e => e.Date).ToList();
        List.ItemsSource = items;
        EmptyState.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = L.T("В карантине: ") + Format.Plural(items.Count, L.T("файл"), L.T("файла"), L.T("файлов"));
        _host.SetStatus(L.T("Готово"));
        return Task.CompletedTask;
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not QuarantineEntry q || _host.Overlay.IsBusy) return;
        var ok = await _host.Overlay.ConfirmAsync(L.F("Восстановить «{0}»?", q.FileName),
            L.F("Файл будет возвращён в исходную папку:\n{0}\n\nВосстанавливайте файл, только если уверены, что он безопасен ", q.OriginalPath) +
            L.T("(например, антивирус ошибся). Защитник Windows может снова заблокировать его."),
            L.T("Восстановить"));
        if (!ok) return;
        _host.Overlay.Hide();
        var error = await Task.Run(() => QuarantineService.Restore(q));
        _host.SetStatus(error ?? L.F("Файл восстановлен: {0}", q.OriginalPath));
        ThreatCenter.NotifyChanged();
        await RefreshAsync();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not QuarantineEntry q || _host.Overlay.IsBusy) return;
        var ok = await _host.Overlay.ConfirmAsync(L.F("Удалить «{0}» с ПК?", q.FileName),
            L.T("Файл будет удалён из карантина безвозвратно."), L.T("Удалить"), danger: true);
        if (!ok) return;
        _host.Overlay.Hide();
        var error = await Task.Run(() => QuarantineService.Delete(q));
        _host.SetStatus(error ?? L.F("Файл удалён с ПК: {0}", q.FileName));
        ThreatCenter.NotifyChanged();
        await RefreshAsync();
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

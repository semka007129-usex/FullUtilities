using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FullUtilities.Core;
using FullUtilities.Services;

namespace FullUtilities.UI;

/// <summary>Список программ автозагрузки (антивирус → «Автозагрузка» и Диспетчер задач).</summary>
public partial class StartupListView : UserControl, IRefreshableView
{
    private readonly IAppHost _host;
    private readonly SearchController _search;
    private List<StartupEntry> _items = [];

    public StartupListView(IAppHost host)
    {
        _host = host;
        InitializeComponent();
        _search = new SearchController(SearchBox, List, MatchText, () => _items);
    }

    public async Task RefreshAsync()
    {
        Loading.Visibility = Visibility.Visible;
        _items = await Task.Run(() =>
        {
            var list = StartupService.Load();
            foreach (var e in list)
                e.Icon = e.FilePath is not null ? IconExtractor.Extract(e.FilePath, 0) ?? IconExtractor.Default : IconExtractor.Default;
            return list;
        });
        List.ItemsSource = _items;
        Loading.Visibility = Visibility.Collapsed;
        UpdateCount();
        _search.Apply();
    }

    private void UpdateCount()
    {
        var on = _items.Count(i => i.Enabled);
        CountText.Text = L.F("В автозагрузке: {0} · включено при запуске ПК: {1} · работает сейчас: {2}",
            _items.Count, on, _items.Count(i => i.IsRunning));
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: StartupEntry entry } box) return;
        var want = box.IsChecked == true;
        if (!StartupService.SetEnabled(entry, want))
            _host.SetStatus(L.F("Не удалось изменить автозагрузку «{0}» — нужны права администратора", entry.Name));
        box.IsChecked = entry.Enabled;
        UpdateCount();
    }

    private void List_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) => ListHelpers.SelectItemUnderMouse(e);

    private void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (List.SelectedItem is not StartupEntry s) { e.Handled = true; return; }
        EnableItem.Visibility = s.Enabled ? Visibility.Collapsed : Visibility.Visible;
        DisableItem.Visibility = s.Enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Enable_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is StartupEntry s) { StartupService.SetEnabled(s, true); UpdateCount(); }
    }

    private void Disable_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is StartupEntry s) { StartupService.SetEnabled(s, false); UpdateCount(); }
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not StartupEntry s) return;
        var path = s.FilePath ?? s.FolderFile;
        if (path is null || !ShellHelper.Open(path, select: File.Exists(path)))
            _host.SetStatus(L.F("Файл программы «{0}» не найден", s.Name));
    }

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not StartupEntry s || _host.Overlay.IsBusy) return;
        var ok = await _host.Overlay.ConfirmAsync(L.F("Убрать «{0}» из автозагрузки?", s.Name),
            L.F("Запись автозапуска будет удалена полностью (сама программа останется на компьютере).\n\n{0}\n{1}", s.Location, s.Command),
            L.T("Убрать"), danger: true);
        if (!ok) return;
        _host.Overlay.Hide();
        _host.SetStatus(StartupService.Remove(s) ? L.F("«{0}» убрана из автозагрузки", s.Name) : L.T("Не удалось убрать запись из автозагрузки"));
        await RefreshAsync();
    }
}

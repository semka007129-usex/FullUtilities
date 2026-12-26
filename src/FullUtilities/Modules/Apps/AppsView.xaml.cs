using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using FullUtilities.Core;
using FullUtilities.Services;
using FullUtilities.UI;

namespace FullUtilities.Modules.Apps;

public partial class AppsView : UserControl, IRefreshableView
{
    private readonly IAppHost _host;
    private readonly ObservableCollection<InstalledApp> _items = [];
    private readonly ICollectionView _view;
    private readonly SearchController _search;
    private CancellationTokenSource? _detailsCts;
    private string _sortProperty = nameof(InstalledApp.Name);
    private ListSortDirection _sortDirection = ListSortDirection.Ascending;

    public AppsView(IAppHost host)
    {
        _host = host;
        InitializeComponent();
        _view = CollectionViewSource.GetDefaultView(_items);
        ApplySort();
        List.ItemsSource = _view;
        _search = new SearchController(SearchBox, List, MatchText, () => _items);
    }

    public async Task RefreshAsync()
    {
        _detailsCts?.Cancel();
        _detailsCts = new CancellationTokenSource();
        var ct = _detailsCts.Token;

        Loading.Visibility = Visibility.Visible;
        _host.SetStatus(L.T("Чтение списка установленных программ…"));
        var apps = await Task.Run(() => UninstallRegistry.ReadAll()
            .Where(UninstallRegistry.IsUserVisibleApp)
            .GroupBy(e => (e.DisplayName.ToLowerInvariant(), e.DisplayVersion))
            .Select(g => g.First())
            .Select(e => new InstalledApp(e))
            .ToList());

        _items.Clear();
        foreach (var a in apps) _items.Add(a);
        Loading.Visibility = Visibility.Collapsed;
        CountText.Text = L.T("Установлено: ") + Format.Plural(apps.Count, L.T("программа"), L.T("программы"), L.T("программ"));
        _host.SetStatus(L.T("Готово"));
        _search.Apply();

        _ = LoadDetailsAsync(apps, ct);
    }

    /// <summary>Иконки и размеры подгружаются в фоне, чтобы список появлялся сразу.</summary>
    private static async Task LoadDetailsAsync(List<InstalledApp> apps, CancellationToken ct)
    {
        try
        {
            await Parallel.ForEachAsync(apps, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
                (app, _) => { app.Icon = IconExtractor.ForEntry(app.Entry); return ValueTask.CompletedTask; });

            await Parallel.ForEachAsync(apps.Where(a => a.SizeBytes is null),
                new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = ct },
                (app, token) =>
                {
                    var dir = app.Entry.ResolveInstallDir();
                    if (dir is not null && !PathSafety.IsProtected(dir))
                    {
                        var size = Cleaner.DirectorySize(dir, token);
                        if (size > 0) app.SizeBytes = size;
                    }
                    return ValueTask.CompletedTask;
                });
        }
        catch (OperationCanceledException) { }
    }

    // ---------------- Сортировка ----------------

    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        var prop = (string)((Button)sender).Tag;
        if (_sortProperty == prop)
            _sortDirection = _sortDirection == ListSortDirection.Ascending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        else
        {
            _sortProperty = prop;
            _sortDirection = prop == nameof(InstalledApp.Name) ? ListSortDirection.Ascending : ListSortDirection.Descending;
        }
        ApplySort();
        _search.Apply();
    }

    private void ApplySort()
    {
        _view.SortDescriptions.Clear();
        _view.SortDescriptions.Add(new SortDescription(_sortProperty, _sortDirection));
        var arrow = _sortDirection == ListSortDirection.Ascending ? " ▲" : " ▼";
        HeaderName.Text = L.T("НАЗВАНИЕ") + (_sortProperty == nameof(InstalledApp.Name) ? arrow : "");
        HeaderSize.Text = L.T("РАЗМЕР") + (_sortProperty == nameof(InstalledApp.SortSize) ? arrow : "");
        HeaderDate.Text = L.T("ДАТА УСТАНОВКИ") + (_sortProperty == nameof(InstalledApp.SortDate) ? arrow : "");
    }

    // ---------------- Контекстное меню ----------------

    private void List_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        UI.ListHelpers.SelectItemUnderMouse(e);
    }

    private void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (List.SelectedItem is null) e.Handled = true;
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not InstalledApp app || _host.Overlay.IsBusy) return;
        if (await AppUninstallFlow.RunAsync(app, _host.Overlay))
            await RefreshAsync();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not InstalledApp app) return;
        var dir = LeftoverScanner.GuessInstallDir(app.Entry) ?? app.Entry.ResolveInstallDir();
        if (!ShellHelper.Open(dir))
            _host.SetStatus(L.F("Папка программы «{0}» не найдена", app.Name));
    }

    private void CopyName_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is InstalledApp app)
        {
            try { Clipboard.SetText(app.Name); _host.SetStatus(L.T("Название скопировано")); } catch { }
        }
    }
}

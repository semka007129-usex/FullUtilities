using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using FullUtilities.Core;
using FullUtilities.Modules.Dependencies.Providers;
using FullUtilities.Services;

namespace FullUtilities.Modules.Dependencies;

public partial class DependenciesView : UserControl, IRefreshableView
{
    /// <summary>Все источники зависимостей. Новый источник добавляется сюда.</summary>
    public static IReadOnlyList<IDependencyProvider> Providers { get; } =
    [
        new InstalledPackageProvider(L.T("Python — интерпретаторы"), 10, new Regex(@"^Python Launcher", RegexOptions.IgnoreCase)),
        new PythonProvider(),
        new DotNetProvider(),
        new NuGetProvider(),
        new InstalledPackageProvider(L.T("Java — JDK и JRE"), 40,
            new Regex(@"\b(jdk|jre|openjdk|temurin|zulu|corretto|graalvm|liberica)\b|\bJava(\(TM\))?\s*(SE|\d|Runtime|Development|Update|Auto Updater)", RegexOptions.IgnoreCase),
            L.T("Программы на Java, использующие эту версию, перестанут запускаться.")),
        new InstalledPackageProvider(L.T("Node.js — среда выполнения"), 30, new Regex(@"^Node\.js", RegexOptions.IgnoreCase),
            L.T("Вместе с Node.js перестанут работать глобальные пакеты npm.")),
        new NpmProvider(),
        new InstalledPackageProvider("Microsoft Visual C++ Redistributable", 50,
            new Regex(@"Visual C\+\+.*(Redistributable|Runtime)", RegexOptions.IgnoreCase),
            L.T("Многие программы и игры используют эту библиотеку и могут перестать запускаться.")),
    ];

    private readonly IAppHost _host;
    private readonly ObservableCollection<DependencyItem> _items = [];
    private readonly ICollectionView _view;
    private readonly UI.SearchController _search;
    private bool _loading;

    public DependenciesView(IAppHost host)
    {
        _host = host;
        InitializeComponent();
        _view = CollectionViewSource.GetDefaultView(_items);
        _view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DependencyItem.Category)));
        _view.SortDescriptions.Add(new SortDescription(nameof(DependencyItem.Order), ListSortDirection.Ascending));
        _view.SortDescriptions.Add(new SortDescription(nameof(DependencyItem.Category), ListSortDirection.Ascending));
        _view.SortDescriptions.Add(new SortDescription(nameof(DependencyItem.Name), ListSortDirection.Ascending));
        List.ItemsSource = _view;
        _search = new UI.SearchController(SearchBox, List, MatchText, () => _items);
    }

    public async Task RefreshAsync()
    {
        if (_loading) return;
        _loading = true;
        Loading.Visibility = Visibility.Visible;
        _host.SetStatus(L.T("Поиск зависимостей…"));
        try
        {
            var errors = 0;
            var tasks = Providers.Select(async p =>
            {
                try { return await Task.Run(() => p.ScanAsync(CancellationToken.None)); }
                catch { Interlocked.Increment(ref errors); return (IReadOnlyList<DependencyItem>)[]; }
            });
            var results = await Task.WhenAll(tasks);

            _items.Clear();
            foreach (var item in results.SelectMany(r => r)) _items.Add(item);
            CountText.Text = L.T("Найдено: ") + Format.Plural(_items.Count, L.T("зависимость"), L.T("зависимости"), L.T("зависимостей"));
            _host.SetStatus(errors > 0 ? L.F("Готово (источников с ошибкой: {0})", errors) : L.T("Готово"));
            _search.Apply();
        }
        finally
        {
            Loading.Visibility = Visibility.Collapsed;
            _loading = false;
        }
    }

    private void List_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        UI.ListHelpers.SelectItemUnderMouse(e);
    }

    private void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (List.SelectedItem is null) e.Handled = true;
    }

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not DependencyItem item || _host.Overlay.IsBusy) return;
        var ov = _host.Overlay;
        var title = string.IsNullOrWhiteSpace(item.Version) || item.Name.Contains(item.Version)
            ? item.Name : $"{item.Name} {item.Version}";

        var message = L.F("Раздел: {0}\n\n", item.Category);
        if (item.Warning is not null) message += "⚠ " + item.Warning + "\n\n";
        message += L.T("Зависимость будет полностью удалена с компьютера. Это действие нельзя отменить.");

        if (!await ov.ConfirmAsync(L.F("Удалить «{0}»?", title), message, L.T("Удалить"), danger: true)) return;

        ov.Begin(L.F("Удаление «{0}»", title));
        ov.SetStatus(L.T("Удаление…"));
        bool ok;
        using (var cts = new CancellationTokenSource())
        {
            ov.SetCancel(L.T("Прервать"), cts.Cancel);
            try { ok = await item.Provider.RemoveAsync(item, ov, cts.Token); }
            catch (OperationCanceledException) { ov.Log(LogKind.Warning, L.T("Операция прервана")); ok = false; }
            catch (Exception ex) { ov.Log(LogKind.Error, ex.Message); ok = false; }
            ov.ClearCancel();
        }
        AppLog.Write(ok ? LogLevel.Info : LogLevel.Warning, ok ? "dep.remove" : "dep.remove.failed", $"{item.Category}: {title}");
        await ov.FinishAsync(ok, ok ? L.T("Зависимость полностью удалена") : L.T("Удалить полностью не удалось — подробности в журнале выше"));
        await RefreshAsync();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not DependencyItem item) return;
        var path = item.FolderPath;
        var ok = path is not null && (Directory.Exists(path) || File.Exists(path)) &&
                 ShellHelper.Open(path, select: File.Exists(path) || path.EndsWith(".dist-info", StringComparison.OrdinalIgnoreCase));
        if (!ok) _host.SetStatus(L.F("Папка для «{0}» не найдена", item.Name));
    }

    private void CopyName_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is DependencyItem item)
        {
            try { Clipboard.SetText(item.Name); _host.SetStatus(L.T("Название скопировано")); } catch { }
        }
    }
}

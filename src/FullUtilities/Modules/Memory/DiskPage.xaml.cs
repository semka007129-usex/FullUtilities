using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FullUtilities.Core;
using FullUtilities.Services;
using FullUtilities.Services.Storage;

namespace FullUtilities.Modules.Memory;

/// <summary>Строка нижнего списка: папка или файл текущей папки.</summary>
public sealed class EntryRow
{
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public bool IsDir { get; init; }
    public bool IsAggregate { get; init; }
    public long Size { get; init; }
    public DirNode? Node { get; init; }
    public string Details { get; init; } = "";
    public double BarWidth { get; init; }
    public double DiskPercent { get; init; }

    public string Glyph => IsAggregate ? "" : IsDir ? "" : "";
    public Brush GlyphBrush => (Brush)Application.Current.FindResource(IsDir || IsAggregate ? "B.MatchBorder" : "B.TextDim");
    public string SizeText => Format.Size(Size);
    public string PercentText => DiskPercent >= 0.01 ? $"{DiskPercent:0.##}%" : "<0,01%";
}

/// <summary>Анализ диска: карта (вверху) и список содержимого папок (внизу).</summary>
public partial class DiskPage : UserControl, IRefreshableView
{
    private readonly IAppHost _host;
    private readonly MemoryView _owner;
    private readonly DriveRow _drive;
    private CancellationTokenSource? _cts;
    private DirNode? _root;
    private DirNode? _current;

    public DiskPage(IAppHost host, MemoryView owner, DriveRow drive)
    {
        _host = host;
        _owner = owner;
        _drive = drive;
        InitializeComponent();
        TitleText.Text = drive.Title;
        SummaryText.Text = L.F("{0} · занято {1} из {2}", drive.Subtitle, Format.Size(drive.Used), Format.Size(drive.Total));
        Map.NodeClicked += node => OpenInExplorer(node);
        Map.NodeRightClicked += ShowMapMenu;
    }

    public void Cancel() => _cts?.Cancel();

    public async Task RefreshAsync()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        Loading.Visibility = Visibility.Visible;
        LoadingTitle.Text = L.F("Анализ диска {0}…", _drive.Title);
        var progress = new DiskScanner.Progress();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += (_, _) =>
        {
            LoadingText.Text = L.F("Найдено файлов: {0:N0} · {1}", progress.Files, Format.Size(progress.Bytes));
            LoadingPath.Text = progress.Current;
        };
        timer.Start();
        _host.SetStatus(L.F("Анализ диска {0}…", _drive.Title));

        try
        {
            var path = _current?.FullPath;
            _root = await Task.Run(() => DiskScanner.Scan(_drive.Root, progress, ct), ct);
            Map.Root = _root;
            ShowFolder(FindNode(path) ?? _root);
            _host.SetStatus(L.F("Анализ завершён: {0:N0} файлов, {1}", progress.Files, Format.Size(_root.Size)));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _host.SetStatus(L.T("Ошибка анализа диска: ") + ex.Message); }
        finally
        {
            timer.Stop();
            if (!ct.IsCancellationRequested) Loading.Visibility = Visibility.Collapsed;
        }
    }

    private DirNode? FindNode(string? path)
    {
        if (path is null || _root is null) return null;
        var node = _root;
        while (!node.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase))
        {
            var next = node.Children.FirstOrDefault(c => c.IsDir &&
                path.StartsWith(c.FullPath.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ||
                c.IsDir && c.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (next is null) return null;
            node = next;
        }
        return node;
    }

    // ---------------- Нижний список ----------------

    private void ShowFolder(DirNode folder)
    {
        _current = folder;
        PathText.Text = folder.FullPath;
        UpButton.IsEnabled = folder.Parent is not null;
        FolderInfo.Text = L.F("{0} · файлов: {1:N0}", Format.Size(folder.Size), folder.FileCount);

        var rows = new List<EntryRow>();
        var max = Math.Max(1, folder.Size);
        foreach (var dir in folder.Children.Where(c => c.IsDir))
            rows.Add(Row(dir.Name, dir.FullPath, true, dir.Size, dir, L.F("  ·  папка, файлов: {0:N0}", dir.FileCount), max));

        // Файлы читаются прямо с диска, чтобы показать все, а не только крупнейшие
        try
        {
            var opts = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var f in new DirectoryInfo(folder.FullPath).EnumerateFiles("*", opts))
            {
                long len;
                try { len = f.Length; } catch { continue; }
                var ext = string.IsNullOrEmpty(f.Extension) ? L.T("файл") : f.Extension.TrimStart('.').ToUpperInvariant();
                rows.Add(Row(f.Name, f.FullName, false, len, null, $"  ·  {ext}", max));
            }
        }
        catch { }

        Entries.ItemsSource = rows.OrderByDescending(r => r.Size).ToList();
    }

    private EntryRow Row(string name, string path, bool isDir, long size, DirNode? node, string details, long max) => new()
    {
        Name = name,
        FullPath = path,
        IsDir = isDir,
        Size = size,
        Node = node,
        Details = details,
        BarWidth = 158.0 * size / max,
        DiskPercent = _drive.Total > 0 ? 100.0 * size / _drive.Total : 0,
    };

    private void Up_Click(object sender, RoutedEventArgs e)
    {
        if (_current?.Parent is { } parent) ShowFolder(parent);
    }

    private void Entries_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Entries.SelectedItem is EntryRow { IsDir: true, Node: { } node }) ShowFolder(node);
    }

    private void Entries_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) => UI.ListHelpers.SelectItemUnderMouse(e);

    private void Entries_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (Entries.SelectedItem is not EntryRow row) { e.Handled = true; return; }
        OpenItem.Visibility = row.IsDir ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenEntry_Click(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is EntryRow { Node: { } node }) ShowFolder(node);
    }

    private void ExplorerEntry_Click(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is EntryRow row) ShellHelper.Open(row.FullPath, select: true);
    }

    private async void DeleteEntry_Click(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is EntryRow row) await DeleteAsync(row.FullPath, row.IsDir, row.Size, row.Node);
    }

    // ---------------- Карта ----------------

    private void OpenInExplorer(DirNode node)
    {
        if (node.IsAggregate || node.IsDir) ShellHelper.Open(node.FullPath);
        else ShellHelper.Open(node.FullPath, select: true);
    }

    private void ShowMapMenu(DirNode node)
    {
        var menu = new ContextMenu();
        var title = node.IsAggregate ? node.Name : node.Name + "  ·  " + Format.Size(node.Size);
        menu.Items.Add(new MenuItem { Header = title, IsEnabled = false });
        menu.Items.Add(new Separator());

        var explorer = new MenuItem { Header = L.T("Открыть в проводнике"), Icon = Glyph("") };
        explorer.Click += (_, _) => OpenInExplorer(node);
        menu.Items.Add(explorer);

        var folder = node.IsDir ? node : node.Parent;
        if (folder is not null)
        {
            var show = new MenuItem { Header = L.T("Показать в списке ниже"), Icon = Glyph("") };
            show.Click += (_, _) => ShowFolder(folder);
            menu.Items.Add(show);
        }

        if (!node.IsAggregate && node.Parent is not null)
        {
            menu.Items.Add(new Separator());
            var delete = new MenuItem
            {
                Header = node.IsDir ? L.T("Удалить папку с ПК полностью") : L.T("Удалить файл с ПК"),
                Icon = Glyph(""),
                Foreground = (Brush)FindResource("B.DangerHover"),
            };
            delete.Click += async (_, _) => await DeleteAsync(node.FullPath, node.IsDir, node.Size, node);
            menu.Items.Add(delete);
        }
        menu.PlacementTarget = Map;
        menu.IsOpen = true;
    }

    private TextBlock Glyph(string g) => new() { Text = g, Style = (Style)FindResource("MenuGlyph") };

    // ---------------- Удаление ----------------

    private async Task DeleteAsync(string path, bool isDir, long size, DirNode? node)
    {
        var ov = _host.Overlay;
        if (ov.IsBusy) return;
        if (PathSafety.IsProtected(path))
        {
            ov.Begin(L.T("Удаление невозможно"));
            ov.Log(LogKind.Warning, path);
            await ov.FinishAsync(false, L.T("Это системная или защищённая папка Windows — её удаление может сломать систему"));
            return;
        }

        var ok = await ov.ConfirmAsync(isDir ? L.T("Удалить папку полностью?") : L.T("Удалить файл?"),
            L.F("{0}\n\nРазмер: {1}. {2} безвозвратно, минуя корзину.", path, Format.Size(size), (isDir ? L.T("Папка будет удалена со всем содержимым") : L.T("Файл будет удалён"))),
            L.T("Удалить"), danger: true);
        if (!ok) return;

        ov.Begin(isDir ? L.T("Удаление папки") : L.T("Удаление файла"));
        ov.SetStatus(path);
        var result = await Task.Run(() => isDir ? Cleaner.DeleteDirectory(path, ov) : Cleaner.DeleteFile(path, ov));

        if (result is CleanResult.Deleted or CleanResult.ScheduledOnReboot or CleanResult.NotFound)
        {
            UpdateTree(path, size, node);
            await ov.FinishAsync(true, result == CleanResult.ScheduledOnReboot
                ? L.T("Часть файлов занята — они будут удалены после перезагрузки")
                : L.F("Освобождено {0}", Format.Size(size)), warning: result == CleanResult.ScheduledOnReboot);
        }
        else
        {
            await ov.FinishAsync(false, L.T("Удалить не удалось — подробности в журнале выше"));
        }
    }

    /// <summary>Убирает удалённый элемент из дерева без повторного сканирования диска.</summary>
    private void UpdateTree(string path, long size, DirNode? node)
    {
        if (node?.Parent is { } parent)
        {
            parent.Remove(node);
        }
        else if (_current is not null)
        {
            // Файл не входил в дерево (мелкий) — уменьшаем «Прочие файлы» и размеры папок
            var agg = _current.Children.FirstOrDefault(c => c.IsAggregate);
            if (agg is not null) { agg.Size = Math.Max(0, agg.Size - size); agg.FileCount--; }
            for (var n = _current; n is not null; n = n.Parent) { n.Size -= size; n.LayoutVersion = -1; }
        }
        Map.Refresh();
        if (_current is not null) ShowFolder(_current);
    }

    private void Back_Click(object sender, RoutedEventArgs e) => _owner.ShowDrives();
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => Map.ZoomBy(1.5);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => Map.ZoomBy(1 / 1.5);
    private void ResetZoom_Click(object sender, RoutedEventArgs e) => Map.ResetView();
}

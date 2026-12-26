using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using FullUtilities.Core;
using FullUtilities.Services;
using FullUtilities.Services.SystemInfo;

namespace FullUtilities.Modules.TaskManager;

/// <summary>Строка вкладки «Подробности» — один процесс.</summary>
public sealed class DetailRow : ObservableObject
{
    private double _cpu;
    private long _memory;
    private int _threads, _handles, _priority;
    private ImageSource? _icon;

    public int Pid { get; init; }
    public required string Name { get; init; }
    public string? Path { get; init; }
    public string User { get; init; } = "";

    public double Cpu { get => _cpu; set { if (Set(ref _cpu, value)) OnPropertyChanged(nameof(CpuText)); } }
    public long Memory { get => _memory; set { if (Set(ref _memory, value)) OnPropertyChanged(nameof(MemoryText)); } }
    public int Threads { get => _threads; set => Set(ref _threads, value); }
    public int Handles { get => _handles; set => Set(ref _handles, value); }
    public int Priority { get => _priority; set { if (Set(ref _priority, value)) OnPropertyChanged(nameof(PriorityText)); } }
    public ImageSource? Icon { get => _icon; set => Set(ref _icon, value); }

    public string CpuText => TabUi.Percent(Cpu);
    public string MemoryText => Format.Size(Memory);
    public string PriorityText => SystemActions.PriorityName(Priority);
    public string PathText => Path ?? L.T("Системный процесс (путь недоступен)");
}

public partial class DetailsTab : UserControl, IProcessTab
{
    private readonly IAppHost _host;
    private readonly ObservableCollection<DetailRow> _rows = [];
    private readonly Dictionary<int, DetailRow> _byPid = [];
    private readonly ListCollectionView _view;
    private string _sort = nameof(DetailRow.Cpu);
    private ListSortDirection _dir = ListSortDirection.Descending;

    public DetailsTab(IAppHost host)
    {
        _host = host;
        InitializeComponent();
        _view = (ListCollectionView)CollectionViewSource.GetDefaultView(_rows);
        _view.IsLiveSorting = true;
        _view.Filter = o =>
        {
            var q = FilterBox.Text.Trim();
            if (q.Length == 0) return true;
            var r = (DetailRow)o;
            return r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || r.User.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Pid.ToString() == q;
        };
        List.ItemsSource = _view;
        FilterBox.TextChanged += (_, _) => _view.Refresh();

        var headers = new (int Col, string Text, string Prop, HorizontalAlignment Align)[]
        {
            (1, L.T("ИМЯ"), nameof(DetailRow.Name), HorizontalAlignment.Left),
            (2, "PID", nameof(DetailRow.Pid), HorizontalAlignment.Left),
            (3, L.T("ПОЛЬЗОВАТЕЛЬ"), nameof(DetailRow.User), HorizontalAlignment.Left),
            (4, L.T("ЦП"), nameof(DetailRow.Cpu), HorizontalAlignment.Right),
            (5, L.T("ПАМЯТЬ"), nameof(DetailRow.Memory), HorizontalAlignment.Right),
            (6, L.T("ПОТОКИ"), nameof(DetailRow.Threads), HorizontalAlignment.Right),
            (7, L.T("ДЕСКРИПТ."), nameof(DetailRow.Handles), HorizontalAlignment.Right),
            (8, L.T("ПРИОРИТЕТ"), nameof(DetailRow.Priority), HorizontalAlignment.Right),
        };
        foreach (var (col, text, prop, align) in headers)
        {
            var h = TabUi.SortHeader(text, prop, SortBy, align);
            Grid.SetColumn(h, col);
            Header.Children.Add(h);
        }
        ApplySort();
    }

    private void SortBy(string p)
    {
        _dir = _sort == p && _dir == ListSortDirection.Descending ? ListSortDirection.Ascending
            : p is nameof(DetailRow.Name) or nameof(DetailRow.User) or nameof(DetailRow.Pid) ? ListSortDirection.Ascending : ListSortDirection.Descending;
        _sort = p;
        ApplySort();
    }

    private void ApplySort()
    {
        _view.SortDescriptions.Clear();
        _view.SortDescriptions.Add(new SortDescription(_sort, _dir));
        _view.LiveSortingProperties.Clear();
        _view.LiveSortingProperties.Add(_sort);
    }

    public void Update(List<ProcInfo> processes)
    {
        var seen = new HashSet<int>();
        foreach (var p in processes)
        {
            seen.Add(p.Pid);
            if (!_byPid.TryGetValue(p.Pid, out var row))
            {
                row = new DetailRow { Pid = p.Pid, Name = p.Name + ".exe", Path = p.Path, User = p.User };
                _byPid[p.Pid] = row;
                _rows.Add(row);
            }
            row.Cpu = p.Cpu;
            row.Memory = p.Memory;
            row.Threads = p.Threads;
            row.Handles = p.Handles;
            row.Priority = p.PriorityClass;
            row.Icon = ProcessIcons.Get(p.Path);
        }
        foreach (var gone in _byPid.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _rows.Remove(_byPid[gone]);
            _byPid.Remove(gone);
        }
        // Пересортировка по свежим значениям (выделение сохраняется; не мешаем открытому меню)
        if (List.ContextMenu?.IsOpen != true)
        {
            var selected = List.SelectedItem;
            _view.Refresh();
            if (selected is not null) List.SelectedItem = selected;
        }
        ProcessIcons.Preload(_rows.Select(r => r.Path), () => { foreach (var r in _rows) r.Icon = ProcessIcons.Get(r.Path); });
        CountText.Text = L.F("Процессов: {0}", _rows.Count);
    }

    private void List_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) => UI.ListHelpers.SelectItemUnderMouse(e);

    private void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (List.SelectedItem is null) e.Handled = true;
    }

    private async Task KillAsync(bool tree)
    {
        if (List.SelectedItem is not DetailRow row || _host.Overlay.IsBusy) return;
        var name = row.Name.Replace(".exe", "");
        if (SystemActions.CriticalProcesses.Contains(name))
        {
            _host.SetStatus(L.F("«{0}» — системный процесс Windows, его завершение приведёт к сбою системы", row.Name));
            return;
        }
        var ok = await _host.Overlay.ConfirmAsync(
            tree ? L.F("Завершить дерево процессов «{0}»?", row.Name) : L.F("Завершить процесс «{0}»?", row.Name),
            L.F("PID {0}. {1}Несохранённые данные будут потеряны.", row.Pid, tree ? L.T("Будут завершены и все запущенные им процессы. ") : ""),
            L.T("Завершить"), danger: true);
        if (!ok) return;
        _host.Overlay.Hide();
        var err = SystemActions.Kill(row.Pid, tree);
        _host.SetStatus(err ?? L.F("Процесс {0} завершён", row.Name));
    }

    private async void Kill_Click(object sender, RoutedEventArgs e) => await KillAsync(tree: false);
    private async void KillTree_Click(object sender, RoutedEventArgs e) => await KillAsync(tree: true);

    private void Priority_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not DetailRow row) return;
        var priority = Enum.Parse<ProcessPriorityClass>((string)((MenuItem)sender).Tag);
        var err = SystemActions.SetPriority(row.Pid, priority);
        _host.SetStatus(err is null ? L.F("Приоритет {0} изменён", row.Name) : L.F("Не удалось изменить приоритет: {0}", err));
    }

    private void OpenLocation_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is DetailRow { Path: { } path } && File.Exists(path)) ShellHelper.Open(path, select: true);
        else _host.SetStatus(L.T("Расположение файла недоступно (системный процесс)"));
    }
}

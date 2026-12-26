using System.Collections.ObjectModel;
using System.ComponentModel;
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

/// <summary>Строка вкладки «Процессы» — все процессы одной программы.</summary>
public sealed class ProcessGroupRow : ObservableObject
{
    private string _title = "";
    private int _count;
    private double _cpu, _disk;
    private long _memory;
    private string _group = "";
    private ImageSource? _icon;

    public required string Key { get; init; }
    public string? Path { get; set; }
    public List<int> Pids { get; set; } = [];

    public string Title { get => _title; set => Set(ref _title, value); }
    public int Count { get => _count; set { if (Set(ref _count, value)) OnPropertyChanged(nameof(CountText)); } }
    public double Cpu { get => _cpu; set { if (Set(ref _cpu, value)) OnPropertyChanged(nameof(CpuText)); } }
    public long Memory { get => _memory; set { if (Set(ref _memory, value)) OnPropertyChanged(nameof(MemoryText)); } }
    public double Disk { get => _disk; set { if (Set(ref _disk, value)) OnPropertyChanged(nameof(DiskText)); } }
    public string Group { get => _group; set => Set(ref _group, value); }
    public bool IsSuspended { get; set; }
    public ImageSource? Icon { get => _icon; set => Set(ref _icon, value); }

    public string CountText => Count > 1 ? $"  ({Count})" : "";
    public string CpuText => TabUi.Percent(Cpu);
    public string MemoryText => Format.Size(Memory);
    public string DiskText => TabUi.Rate(Disk);
}

public partial class ProcessesTab : UserControl, IProcessTab
{
    private readonly IAppHost _host;
    private readonly ObservableCollection<ProcessGroupRow> _rows = [];
    private readonly Dictionary<string, ProcessGroupRow> _byKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly ListCollectionView _view;
    private string _sort = nameof(ProcessGroupRow.Cpu);
    private ListSortDirection _dir = ListSortDirection.Descending;

    public ProcessesTab(IAppHost host)
    {
        _host = host;
        InitializeComponent();
        _view = (ListCollectionView)CollectionViewSource.GetDefaultView(_rows);
        _view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ProcessGroupRow.Group)));
        _view.IsLiveSorting = true;
        _view.IsLiveGrouping = true;
        _view.LiveGroupingProperties.Add(nameof(ProcessGroupRow.Group));
        _view.Filter = o => FilterBox.Text.Length == 0 || ((ProcessGroupRow)o).Title.Contains(FilterBox.Text, StringComparison.CurrentCultureIgnoreCase)
                                                      || ((ProcessGroupRow)o).Key.Contains(FilterBox.Text, StringComparison.OrdinalIgnoreCase);
        List.ItemsSource = _view;
        FilterBox.TextChanged += (_, _) => _view.Refresh();

        AddHeader(1, L.T("ИМЯ"), nameof(ProcessGroupRow.Title), HorizontalAlignment.Left);
        AddHeader(2, L.T("ЦП"), nameof(ProcessGroupRow.Cpu), HorizontalAlignment.Right);
        AddHeader(3, L.T("ПАМЯТЬ"), nameof(ProcessGroupRow.Memory), HorizontalAlignment.Right);
        AddHeader(4, L.T("ДИСК"), nameof(ProcessGroupRow.Disk), HorizontalAlignment.Right);
        ApplySort();
    }

    private void AddHeader(int column, string text, string property, HorizontalAlignment align)
    {
        var h = TabUi.SortHeader(text, property, SortBy, align);
        Grid.SetColumn(h, column);
        Header.Children.Add(h);
    }

    private void SortBy(string property)
    {
        _dir = _sort == property && _dir == ListSortDirection.Descending ? ListSortDirection.Ascending
            : property == nameof(ProcessGroupRow.Title) ? ListSortDirection.Ascending : ListSortDirection.Descending;
        _sort = property;
        ApplySort();
    }

    private void ApplySort()
    {
        _view.SortDescriptions.Clear();
        _view.SortDescriptions.Add(new SortDescription(nameof(ProcessGroupRow.Group), ListSortDirection.Ascending));
        _view.SortDescriptions.Add(new SortDescription(_sort, _dir));
        _view.LiveSortingProperties.Clear();
        _view.LiveSortingProperties.Add(nameof(ProcessGroupRow.Group));
        _view.LiveSortingProperties.Add(_sort);
        _view.Refresh();
    }

    public void Update(List<ProcInfo> processes)
    {
        var apps = L.T("Приложения");
        var background = L.T("Фоновые процессы");
        var suspended = L.T("Приостановленные до конца сеанса");
        var groups = processes.Where(p => p.Pid > 4).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var g in groups)
        {
            seen.Add(g.Key);
            var first = g.FirstOrDefault(p => p.Path is not null) ?? g.First();
            if (!_byKey.TryGetValue(g.Key, out var row))
            {
                row = new ProcessGroupRow { Key = g.Key };
                _byKey[g.Key] = row;
                _rows.Add(row);
            }
            row.Path = first.Path;
            row.Pids = g.Select(p => p.Pid).ToList();
            row.Title = first.DisplayName;
            row.Count = row.Pids.Count;
            row.Cpu = g.Sum(p => p.Cpu);
            row.Memory = g.Sum(p => p.Memory);
            row.Disk = g.Sum(p => p.DiskRate);
            row.IsSuspended = row.Pids.Any(SuspendedProcesses.IsSuspended);
            row.Group = row.IsSuspended ? suspended : g.Any(p => p.HasWindow) ? apps : background;
            row.Icon = ProcessIcons.Get(first.Path);
        }
        foreach (var gone in _byKey.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _rows.Remove(_byKey[gone]);
            _byKey.Remove(gone);
        }

        // Пересортировка по свежим значениям (выделение сохраняется; не мешаем открытому меню)
        if (List.ContextMenu?.IsOpen != true)
        {
            var selected = List.SelectedItem;
            _view.Refresh();
            if (selected is not null) List.SelectedItem = selected;
        }
        ProcessIcons.Preload(_rows.Select(r => r.Path), () => { foreach (var r in _rows) r.Icon = ProcessIcons.Get(r.Path); });
        CountText.Text = L.F("Программ: {0} · процессов: {1}", _rows.Count, processes.Count);
    }

    private void List_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) => UI.ListHelpers.SelectItemUnderMouse(e);

    private void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (List.SelectedItem is not ProcessGroupRow row) { e.Handled = true; return; }
        SuspendItem.Visibility = row.IsSuspended ? Visibility.Collapsed : Visibility.Visible;
        ResumeItem.Visibility = row.IsSuspended ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Заморозить программу до конца сеанса Windows и освободить занятую ею память.</summary>
    private async void Suspend_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not ProcessGroupRow row || _host.Overlay.IsBusy) return;
        if (SuspendedProcesses.Protected.Contains(row.Key))
        {
            _host.SetStatus(L.F("«{0}» нельзя приостановить: без него перестанет работать Windows", row.Key));
            return;
        }
        var ok = await _host.Overlay.ConfirmAsync(L.F("Приостановить «{0}»?", row.Title),
            L.F("Все процессы программы ({0}) будут заморожены до конца сеанса Windows: они перестанут нагружать процессор, а занятая ими оперативная память освободится (данные переместятся в файл подкачки).\n\nПока программа приостановлена, она не работает. Вернуть её можно в любой момент: правая кнопка мыши → «Возобновить». После перезагрузки ПК программа запустится как обычно.", row.Count),
            L.T("Приостановить"));
        if (!ok) return;
        _host.Overlay.Hide();
        long freed = 0;
        var errors = new List<string>();
        foreach (var pid in row.Pids)
        {
            if (SuspendedProcesses.Suspend(pid, out var f) is { } err) errors.Add(err);
            freed += f;
        }
        _host.SetStatus(errors.Count == 0
            ? L.F("«{0}» приостановлена до конца сеанса · освобождено памяти: {1}", row.Title, Format.Size(freed))
            : L.F("Не удалось приостановить: {0}", errors[0]));
    }

    private void Resume_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not ProcessGroupRow row) return;
        var errors = row.Pids.Select(SuspendedProcesses.Resume).OfType<string>().ToList();
        _host.SetStatus(errors.Count == 0 ? L.F("«{0}» снова работает", row.Title) : L.F("Не удалось возобновить: {0}", errors[0]));
    }

    private async void EndTask_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not ProcessGroupRow row || _host.Overlay.IsBusy) return;
        if (SystemActions.CriticalProcesses.Contains(row.Key))
        {
            _host.SetStatus(L.F("«{0}» — системный процесс Windows, его завершение приведёт к сбою системы", row.Key));
            return;
        }
        var ok = await _host.Overlay.ConfirmAsync(L.F("Снять задачу «{0}»?", row.Title),
            L.F("Будут завершены все процессы программы ({0}). Несохранённые данные в ней будут потеряны.", row.Count),
            L.T("Снять задачу"), danger: true);
        if (!ok) return;
        _host.Overlay.Hide();
        var errors = row.Pids.Select(pid => SystemActions.Kill(pid, tree: true)).Where(err => err is not null).ToList();
        _host.SetStatus(errors.Count == 0 ? L.F("Задача «{0}» снята", row.Title) : L.F("Не удалось завершить: {0}", errors[0]));
    }

    private void OpenLocation_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is ProcessGroupRow { Path: { } path } && File.Exists(path)) ShellHelper.Open(path, select: true);
        else _host.SetStatus(L.T("Расположение файла недоступно (системный процесс)"));
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is ProcessGroupRow { Path: { } path })
            try { Clipboard.SetText(path); } catch { }
    }
}

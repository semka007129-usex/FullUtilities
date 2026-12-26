using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FullUtilities.Core;
using FullUtilities.Services;
using FullUtilities.Services.SystemInfo;

namespace FullUtilities.Modules.TaskManager;

public sealed record HistoryRow(string Title, ImageSource? Icon, TimeSpan CpuTime, TimeSpan RunTime, long Read, long Write, long Peak)
{
    public string CpuTimeText => CpuTime.ToString(@"hh\:mm\:ss");
    public string RunTimeText => TabUi.Duration(RunTime);
    public string ReadText => Format.Size(Read);
    public string WriteText => Format.Size(Write);
    public string PeakText => Format.Size(Peak);
}

/// <summary>Вкладка «Журнал приложений».</summary>
public partial class AppHistoryTab : UserControl, IProcessTab
{
    private string _sort = nameof(HistoryRow.CpuTime);
    private bool _desc = true;
    private List<ProcInfo> _last = [];
    private DateTime _updated;

    public AppHistoryTab()
    {
        InitializeComponent();
        var headers = new (int Col, string Text, string Prop, HorizontalAlignment Align)[]
        {
            (1, L.T("ПРОГРАММА"), nameof(HistoryRow.Title), HorizontalAlignment.Left),
            (2, L.T("ВРЕМЯ ЦП"), nameof(HistoryRow.CpuTime), HorizontalAlignment.Right),
            (3, L.T("РАБОТАЕТ"), nameof(HistoryRow.RunTime), HorizontalAlignment.Right),
            (4, L.T("ПРОЧИТАНО"), nameof(HistoryRow.Read), HorizontalAlignment.Right),
            (5, L.T("ЗАПИСАНО"), nameof(HistoryRow.Write), HorizontalAlignment.Right),
            (6, L.T("ПИК ПАМЯТИ"), nameof(HistoryRow.Peak), HorizontalAlignment.Right),
        };
        foreach (var (col, text, prop, align) in headers)
        {
            var h = TabUi.SortHeader(text, prop, p => { _desc = _sort != p || !_desc; _sort = p; Render(); }, align);
            Grid.SetColumn(h, col);
            Header.Children.Add(h);
        }
    }

    public void Update(List<ProcInfo> processes)
    {
        _last = processes;
        if (DateTime.Now - _updated < TimeSpan.FromSeconds(4)) return; // накопительные данные — чаще не нужно
        _updated = DateTime.Now;
        Render();
    }

    private void Render()
    {
        var now = DateTime.Now;
        var rows = _last.Where(p => p.Pid > 4).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(g =>
        {
            var first = g.FirstOrDefault(p => p.Path is not null) ?? g.First();
            var start = g.Where(p => p.StartTime is not null).Select(p => p.StartTime!.Value).DefaultIfEmpty(now).Min();
            return new HistoryRow(first.DisplayName, ProcessIcons.Get(first.Path),
                TimeSpan.FromTicks(g.Sum(p => p.CpuTime.Ticks)), now - start,
                g.Sum(p => p.IoRead), g.Sum(p => p.IoWrite), g.Max(p => p.PeakMemory));
        });
        var prop = TypeDescriptor.GetProperties(typeof(HistoryRow))[_sort]!;
        rows = _desc ? rows.OrderByDescending(r => prop.GetValue(r)) : rows.OrderBy(r => prop.GetValue(r));
        var selected = (List.SelectedItem as HistoryRow)?.Title;
        List.ItemsSource = rows.ToList();
        if (selected is not null) List.SelectedItem = ((List<HistoryRow>)List.ItemsSource).FirstOrDefault(r => r.Title == selected);
    }
}

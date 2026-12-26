using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FullUtilities.Core;
using FullUtilities.Services;
using FullUtilities.Services.SystemInfo;
using FullUtilities.UI;

namespace FullUtilities.Modules.TaskManager;

/// <summary>Диспетчер задач: вкладки и общий сбор данных о процессах.</summary>
public partial class TaskManagerView : UserControl, IRefreshableView
{
    private readonly IAppHost _host;
    private readonly ProcessSampler _sampler = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<string, FrameworkElement> _tabs = [];
    private readonly (string Key, string Glyph, string Title)[] _tabList =
    [
        ("processes", "", L.T("Процессы")),
        ("performance", "", L.T("Производительность")),
        ("history", "", L.T("Журнал приложений")),
        ("startup", "", L.T("Автозагрузка")),
        ("users", "", L.T("Пользователи")),
        ("details", "", L.T("Подробности")),
        ("services", "", L.T("Службы")),
    ];
    private string _current = "processes";
    private bool _sampling;
    private List<ProcInfo> _last = [];

    public TaskManagerView(IAppHost host)
    {
        _host = host;
        InitializeComponent();
        foreach (var (key, glyph, title) in _tabList)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 3, 4, 3) };
            content.Children.Add(new TextBlock
            {
                Text = glyph, FontFamily = (System.Windows.Media.FontFamily)FindResource("F.Icons"), FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
            });
            content.Children.Add(new TextBlock { Text = L.T(title), FontSize = 14.5, VerticalAlignment = VerticalAlignment.Center });
            var tab = new RadioButton
            {
                Style = (Style)FindResource("Chip"), GroupName = "TmTabs", Content = content,
                IsChecked = key == _current, Margin = new Thickness(0, 0, 8, 6),
            };
            tab.Checked += async (_, _) => await ShowTabAsync(key);
            Tabs.Children.Add(tab);
        }

        _timer.Tick += async (_, _) => await SampleAsync();
        Loaded += async (_, _) => { _timer.Start(); await SampleAsync(); };
        Unloaded += (_, _) => _timer.Stop();
        _ = ShowTabAsync(_current);
    }

    private async Task ShowTabAsync(string key)
    {
        _current = key;
        var isNew = !_tabs.TryGetValue(key, out var tab);
        if (isNew)
        {
            tab = key switch
            {
                "processes" => new ProcessesTab(_host),
                "performance" => new PerformanceTab(),
                "history" => new AppHistoryTab(),
                "startup" => new StartupListView(_host),
                "users" => new UsersTab(),
                "details" => new DetailsTab(_host),
                _ => new ServicesTab(_host),
            };
            _tabs[key] = tab;
        }
        TabHost.Content = tab;
        if (tab is IProcessTab pt && _last.Count > 0) pt.Update(_last);
        if (isNew && tab is IRefreshableView r) await r.RefreshAsync();
    }

    private async Task SampleAsync()
    {
        if (_sampling) return;
        _sampling = true;
        try
        {
            _last = await Task.Run(_sampler.Sample);
            CpuText.Text = L.F("ЦП: {0}", TabUi.Percent(_last.Sum(p => p.Cpu)));
            RamText.Text = L.F("Процессов: {0}", _last.Count);
            if (TabHost.Content is IProcessTab tab) tab.Update(_last);
        }
        catch (Exception ex) { AppLog.Error("taskmgr", L.T("Ошибка сбора сведений о процессах"), ex); }
        finally { _sampling = false; }
    }

    public async Task RefreshAsync()
    {
        await SampleAsync();
        if (TabHost.Content is IRefreshableView r) await r.RefreshAsync();
    }
}

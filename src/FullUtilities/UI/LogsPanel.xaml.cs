using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FullUtilities.Core;
using FullUtilities.Services;

namespace FullUtilities.UI;

/// <summary>Окно «Логи»: отчёт об использовании и журнал событий всех процессов программы.</summary>
public partial class LogsPanel : UserControl
{
    public sealed record StatItem(string Value, string Label, string BrushKey = "B.Text");

    public sealed record Row(LogRecord Record)
    {
        public string TimeText => Record.Time.ToString(L.IsEnglish ? "MM/dd/yyyy HH:mm:ss" : "dd.MM.yyyy HH:mm:ss");
        public string Source => Record.Source;
        public string Message => Record.Message;
        public string EventText => "  · " + Record.Event;
        public string BrushKey => Record.Level switch
        {
            LogLevel.Error => "B.Danger",
            LogLevel.Warning => "B.MatchBorder",
            _ => "B.Success",
        };
    }

    // События, которые считаются «действиями» (без навигации и служебных записей)
    private static readonly string[] ActionPrefixes = ["app.uninstall", "dep.", "scan.", "threat.", "quarantine.", "file.", "disk.", "proc.", "service.", "startup.", "repair.", "console.", "protection.", "settings."];

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private List<LogRecord> _records = [];
    private long _lastSize = -1;
    private string _filter = "all";

    public LogsPanel(double maxHeight)
    {
        InitializeComponent();
        List.Height = Math.Clamp(maxHeight - 260, 180, 520);
        SearchBox.TextChanged += (_, _) => ApplyFilter();
        _timer.Tick += (_, _) => Reload();
        Loaded += (_, _) => { Reload(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    private void Reload(bool force = false)
    {
        var size = AppLog.TotalSize();
        if (!force && size == _lastSize) return; // журнал не менялся
        _lastSize = size;
        _records = AppLog.ReadRecent();
        BuildStats();
        ApplyFilter();
    }

    private void BuildStats()
    {
        int Count(string evt) => _records.Count(r => r.Event == evt);
        var first = _records.Count > 0 ? _records[^1].Time : (DateTime?)null;
        var errors = _records.Count(r => r.Level == LogLevel.Error);
        Stats.ItemsSource = new List<StatItem>
        {
            new(Count("app.start").ToString(), L.T("запусков программы")),
            new(Count("scan.done").ToString(), L.T("проверок на вирусы")),
            new(Count("threat.found").ToString(), L.T("найдено угроз"), Count("threat.found") > 0 ? "B.Danger" : "B.Text"),
            new(_records.Count(r => r.Event.StartsWith("threat.") && r.Event != "threat.found").ToString(), L.T("действий с угрозами")),
            new(Count("app.uninstall").ToString(), L.T("удалено программ")),
            new(Count("dep.remove").ToString(), L.T("удалено зависимостей")),
            new(Count("file.delete").ToString(), L.T("удалено файлов и папок")),
            new(Count("repair.done").ToString(), L.T("операций ремонта ПК")),
            new(errors.ToString(), L.T("ошибок"), errors > 0 ? "B.Danger" : "B.Success"),
            new(first is { } f ? Format.Date(f) : "—", L.T("журнал ведётся с")),
        };
    }

    private void ApplyFilter()
    {
        var q = SearchBox.Text.Trim();
        IEnumerable<LogRecord> items = _records;
        items = _filter switch
        {
            "actions" => items.Where(r => ActionPrefixes.Any(p => r.Event.StartsWith(p))),
            "warn" => items.Where(r => r.Level == LogLevel.Warning),
            "error" => items.Where(r => r.Level == LogLevel.Error),
            _ => items,
        };
        if (q.Length > 0)
            items = items.Where(r => r.Message.Contains(q, StringComparison.CurrentCultureIgnoreCase) || r.Event.Contains(q, StringComparison.OrdinalIgnoreCase));
        var rows = items.Take(2000).Select(r => new Row(r)).ToList();
        List.ItemsSource = rows;
        CountText.Text = L.F("Показано записей: {0} из {1} · обновляется автоматически", rows.Count, _records.Count);
    }

    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        _filter = (string)((RadioButton)sender).Tag;
        if (IsLoaded) ApplyFilter();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        System.IO.Directory.CreateDirectory(AppLog.Dir);
        ShellHelper.Open(AppLog.Dir);
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var text = string.Join(Environment.NewLine, (List.ItemsSource as IEnumerable<Row> ?? [])
            .Select(r => $"{r.TimeText}\t{r.Record.Level}\t{r.Source}\t{r.Record.Event}\t{r.Message}"));
        try { Clipboard.SetText(text); } catch { }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        AppLog.Clear();
        AppLog.Info("settings.logs", L.T("Журнал очищен пользователем"));
        Reload(force: true);
    }
}

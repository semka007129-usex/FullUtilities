using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FullUtilities.Core;
using FullUtilities.Services;
using FullUtilities.Services.Security;

namespace FullUtilities.Modules.Antivirus.Dialogs;

/// <summary>Окно «Уровень угрозы»: список угроз и действия над ними.</summary>
public partial class ThreatsPanel : UserControl
{
    private readonly IAppHost _host;

    private ThreatsPanel(IAppHost host)
    {
        _host = host;
        InitializeComponent();
    }

    public static async Task ShowAsync(IAppHost host)
    {
        var panel = new ThreatsPanel(host);
        host.Overlay.Begin(L.T("Уровень угрозы"));
        host.Overlay.SetStatus(L.T("Загрузка списка угроз…"));
        var threats = await ThreatCenter.LoadAsync();
        panel.Fill(threats);
        await host.Overlay.ShowContentAsync(L.T("Уровень угрозы"), Summary(threats), panel, 860, L.T("Закрыть"), "",
            ThreatItem.SeverityBrushKey(ThreatCenter.Level(threats)));
    }

    private static string Summary(List<ThreatItem> threats)
    {
        var active = threats.Count(t => t.IsActive);
        var level = ThreatCenter.Level(threats);
        return active == 0
            ? L.F("Активных угроз нет · в журнале: {0}", threats.Count)
            : L.F("Уровень: {0} · активных угроз: {1} · всего в журнале: {2}", ThreatItem.SeverityName(level).ToLowerInvariant(), active, threats.Count);
    }

    private void Fill(List<ThreatItem> threats)
    {
        List.ItemsSource = threats;
        List.Height = Math.Clamp(threats.Count * 104, 140, 420);
        EmptyState.Visibility = threats.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Hint.Visibility = threats.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task ActAsync(Func<ThreatItem, string> action)
    {
        if (List.SelectedItem is not ThreatItem t) return;
        var result = await Task.Run(() => action(t));
        var threats = await ThreatCenter.LoadAsync();
        Fill(threats);
        _host.Overlay.SetSubtitle(result);
        _host.SetStatus(result);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e) => await ActAsync(ThreatCenter.Delete);
    private async void Quarantine_Click(object sender, RoutedEventArgs e) => await ActAsync(ThreatCenter.Quarantine);

    private async void Ignore_Click(object sender, RoutedEventArgs e) =>
        await ActAsync(t => { ThreatCenter.Ignore(t); return L.F("Угроза «{0}» будет игнорироваться", t.Name); });

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not ThreatItem t) return;
        var ok = t.FilePath is not null && File.Exists(t.FilePath)
            ? ShellHelper.Open(t.FilePath, select: true)
            : ShellHelper.Open(t.Folder);
        if (!ok) _host.Overlay.SetSubtitle(L.T("Папка угрозы не найдена — возможно, она уже удалена"));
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

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FullUtilities.Core;
using FullUtilities.Services;
using FullUtilities.Services.SystemInfo;

namespace FullUtilities.Modules.TaskManager;

/// <summary>Вкладка «Пользователи»: сеансы входа и ресурсы, которые используют их процессы.</summary>
public sealed class UsersTab : ScrollViewer, IProcessTab
{
    private readonly StackPanel _list = new();
    private List<SessionInfo> _sessions = [];
    private DateTime _sessionsLoaded;

    public UsersTab()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Content = _list;
    }

    public void Update(List<ProcInfo> processes)
    {
        if (DateTime.Now - _sessionsLoaded > TimeSpan.FromSeconds(10))
        {
            _sessions = SystemActions.Sessions();
            _sessionsLoaded = DateTime.Now;
        }

        var res = Application.Current.Resources;
        _list.Children.Clear();
        foreach (var s in _sessions)
        {
            var procs = processes.Where(p => p.SessionId == s.Id).ToList();
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var avatar = new Grid { Width = 46, Height = 46, Margin = new Thickness(0, 0, 16, 0) };
            avatar.Children.Add(new Border { CornerRadius = new CornerRadius(23), Background = (Brush)res["B.Accent"], Opacity = 0.15 });
            avatar.Children.Add(new TextBlock
            {
                Text = "", FontFamily = (FontFamily)res["F.Icons"], FontSize = 22, Foreground = (Brush)res["B.Accent"],
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            });
            grid.Children.Add(avatar);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = string.IsNullOrEmpty(s.Domain) ? s.User : $"{s.Domain}\\{s.User}", FontSize = 16.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)res["B.Text"] });
            info.Children.Add(new TextBlock
            {
                Text = L.F("Сеанс {0} · {1}{2}", s.Id, s.State, s.LogonTime is { } t ? L.F(" · вход: {0}", t.ToString("dd.MM.yyyy HH:mm")) : ""),
                FontSize = 13.5, Foreground = (Brush)res["B.TextDim"], Margin = new Thickness(0, 3, 0, 0),
            });
            Grid.SetColumn(info, 1);
            grid.Children.Add(info);

            var stats = new TextBlock
            {
                Text = L.F("Процессов: {0}\nЦП: {1} · память: {2}", procs.Count, TabUi.Percent(procs.Sum(p => p.Cpu)), Format.Size(procs.Sum(p => p.Memory))),
                FontSize = 14, Foreground = (Brush)res["B.TextDim"], TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(stats, 2);
            grid.Children.Add(stats);

            _list.Children.Add(new Border { Style = (Style)res["Card"], Padding = new Thickness(18, 14, 18, 14), Margin = new Thickness(0, 0, 8, 10), Child = grid });
        }

        if (_sessions.Count == 0)
            _list.Children.Add(new TextBlock { Text = L.T("Не удалось получить список сеансов"), Foreground = (Brush)res["B.TextDim"] });
    }
}

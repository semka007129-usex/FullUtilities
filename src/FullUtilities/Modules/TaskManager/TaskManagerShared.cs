using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FullUtilities.Core;
using FullUtilities.Services;
using FullUtilities.Services.SystemInfo;

namespace FullUtilities.Modules.TaskManager;

/// <summary>Вкладка, получающая свежий снимок процессов.</summary>
public interface IProcessTab
{
    void Update(List<ProcInfo> processes);
}

/// <summary>Кэш иконок программ (извлекаются в фоне).</summary>
public static class ProcessIcons
{
    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Get(string? path) =>
        path is not null && Cache.TryGetValue(path, out var icon) ? icon : IconExtractor.Default;

    /// <summary>Загружает недостающие иконки и вызывает <paramref name="done"/> в UI-потоке.</summary>
    public static void Preload(IEnumerable<string?> paths, Action done)
    {
        var missing = paths.Where(p => p is not null && !Cache.ContainsKey(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (missing.Count == 0) return;
        Task.Run(() =>
        {
            foreach (var p in missing) Cache[p!] = IconExtractor.Extract(p!, 0) ?? IconExtractor.Default;
            Application.Current?.Dispatcher.BeginInvoke(done);
        });
    }
}

/// <summary>Общие элементы оформления вкладок.</summary>
public static class TabUi
{
    public static string Percent(double v) => v < 0.05 ? "0%" : v.ToString(v < 10 ? "0.0" : "0", L.Culture) + "%";

    public static string Rate(double bytesPerSecond) =>
        bytesPerSecond < 1024 ? L.T("0 МБ/с") : L.F("{0} МБ/с", (bytesPerSecond / 1048576).ToString("0.0", L.Culture));

    public static string Duration(TimeSpan t) =>
        t.TotalDays >= 1 ? L.F("{0} дн. {1} ч", (int)t.TotalDays, t.Hours)
        : t.TotalHours >= 1 ? L.F("{0} ч {1} мин", (int)t.TotalHours, t.Minutes)
        : L.F("{0} мин {1} с", t.Minutes, t.Seconds);

    /// <summary>Заголовок колонки с сортировкой по щелчку.</summary>
    public static Button SortHeader(string text, string property, Action<string> onSort, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var b = new Button
        {
            Style = (Style)Application.Current.FindResource("ColumnHeader"),
            Content = L.T(text),
            Tag = property,
            HorizontalAlignment = align,
        };
        b.Click += (_, _) => onSort(property);
        return b;
    }
}

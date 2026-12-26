using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FullUtilities.Services;

namespace FullUtilities.UI;

/// <summary>Элемент списка, поддерживающий подсветку при поиске.</summary>
public interface ISearchable
{
    string SearchText { get; }
    bool IsMatch { get; set; }
}

/// <summary>
/// Поиск по строкам списка: совпадения подсвечиваются (IsMatch), список прокручивается
/// к первому. Enter — следующее совпадение, Shift+Enter — предыдущее, Esc — очистить.
/// </summary>
public sealed class SearchController
{
    private readonly TextBox _box;
    private readonly ListBox _list;
    private readonly TextBlock _counter;
    private readonly Func<IEnumerable<ISearchable>> _source;
    private readonly DispatcherTimer _debounce;
    private List<ISearchable> _matches = [];
    private int _current = -1;

    public SearchController(TextBox box, ListBox list, TextBlock counter, Func<IEnumerable<ISearchable>> source)
    {
        _box = box;
        _list = list;
        _counter = counter;
        _source = source;
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); Apply(); };
        _box.TextChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        _box.PreviewKeyDown += OnKey;
    }

    /// <summary>Повторно применяет текущий запрос (после обновления списка).</summary>
    public void Apply()
    {
        var query = _box.Text.Trim();
        _matches = [];
        _current = -1;

        // Порядок совпадений — как в отображаемом (отсортированном) списке
        var ordered = _list.Items.OfType<ISearchable>().ToList();
        var all = ordered.Count > 0 ? ordered : _source().ToList();
        foreach (var item in all)
        {
            var match = query.Length > 0 && item.SearchText.Contains(query, StringComparison.CurrentCultureIgnoreCase);
            item.IsMatch = match;
            if (match) _matches.Add(item);
        }

        if (query.Length == 0) _counter.Text = "";
        else if (_matches.Count == 0) _counter.Text = L.T("Не найдено");
        else Go(0);
    }

    private void Go(int index)
    {
        if (_matches.Count == 0) return;
        _current = (index % _matches.Count + _matches.Count) % _matches.Count;
        _list.ScrollIntoView(_matches[_current]);
        _counter.Text = L.F("{0} из {1}", _current + 1, _matches.Count);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                if (_debounce.IsEnabled) { _debounce.Stop(); Apply(); }
                else Go(_current + (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1));
                e.Handled = true;
                break;
            case Key.Escape:
                _box.Clear();
                e.Handled = true;
                break;
        }
    }

    public static string CountText(int n) => Format.Plural(n, L.T("элемент"), L.T("элемента"), L.T("элементов"));
}

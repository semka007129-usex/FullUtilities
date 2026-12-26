using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using FullUtilities.Core;

namespace FullUtilities.UI.Controls;

public sealed record LogEntry(string Glyph, Brush Brush, string Text);

public sealed class ChoiceItem : ObservableObject
{
    private bool _isChecked = true;
    public required string Glyph { get; init; }
    public required string Text { get; init; }
    public object? Tag { get; init; }
    public bool IsChecked { get => _isChecked; set => Set(ref _isChecked, value); }
}

/// <summary>
/// Окно по центру интерфейса для подтверждений и длительных операций
/// (индикатор загрузки + журнал мест, которые очищаются).
/// Все методы, кроме <see cref="SetStatus"/> и <see cref="Log"/>, вызываются из UI-потока.
/// </summary>
public partial class OperationOverlay : UserControl, IOperationLog
{
    private const string GlyphInfo = "", GlyphOk = "", GlyphWarn = "", GlyphError = "";

    private readonly ObservableCollection<LogEntry> _log = [];
    private readonly ObservableCollection<ChoiceItem> _choices = [];
    private TaskCompletionSource<bool>? _answer;
    private Action? _secondaryAction;
    private Action? _primaryAction;

    public OperationOverlay()
    {
        InitializeComponent();
        LogList.ItemsSource = _log;
        ChoiceList.ItemsSource = _choices;
    }

    public bool IsBusy => Visibility == Visibility.Visible;

    // ---------------- Подтверждение ----------------

    /// <summary>
    /// Показывает вопрос. При «нет» окно закрывается; при «да» остаётся открытым —
    /// вызывающий код должен затем вызвать <see cref="Begin"/> или <see cref="Hide"/>.
    /// </summary>
    public async Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false, string? cancelText = null)
    {
        ShowCard();
        Reset();
        SetIcon(danger ? "" : GlyphWarn, danger ? "B.Danger" : "B.MatchBorder");
        TitleText.Text = title;
        ShowMessage(message);
        ShowButtons(confirmText, cancelText ?? L.T("Отмена"), danger);
        var ok = await WaitAnswerAsync();
        if (!ok) Hide();
        return ok;
    }

    // ---------------- Окно с произвольным содержимым ----------------

    /// <summary>
    /// Показывает окно с элементом <paramref name="content"/>. Возвращает true, если содержимое
    /// само завершило окно через <see cref="CompleteContent"/>(true) — тогда окно остаётся
    /// открытым для следующего шага (например <see cref="Begin"/>); иначе окно закрывается.
    /// </summary>
    public async Task<bool> ShowContentAsync(string title, string? subtitle, FrameworkElement content,
        double width = 600, string? closeText = null, string glyph = "", string brushKey = "B.Accent")
    {
        ShowCard();
        Reset();
        Card.Width = Math.Min(width, Math.Max(400, HostSize.Width - 48));
        SetIcon(glyph, brushKey);
        TitleText.Text = title;
        StatusText.Text = subtitle ?? "";
        CustomHost.Content = content;
        CustomHost.Visibility = Visibility.Visible;
        SecondaryButton.Content = closeText ?? L.T("Закрыть");
        SecondaryButton.Visibility = Visibility.Visible;

        var ok = await WaitAnswerAsync();
        CustomHost.Content = null;
        CustomHost.Visibility = Visibility.Collapsed;
        if (!ok) Hide();
        return ok;
    }

    /// <summary>Завершает окно <see cref="ShowContentAsync"/> из его содержимого.</summary>
    public void CompleteContent(bool proceed) => _answer?.TrySetResult(proceed);

    /// <summary>Меняет подзаголовок окна (например, результат действия в списке угроз).</summary>
    public void SetSubtitle(string text) => StatusText.Text = text;

    // ---------------- Операция ----------------

    public void Begin(string title, double width = 600)
    {
        ShowCard();
        Reset();
        Card.Width = Math.Min(width, Math.Max(400, HostSize.Width - 48));
        Spin.Visibility = Visibility.Visible;
        TitleText.Text = title;
        _log.Clear();
        LogBorder.Visibility = Visibility.Visible;
    }

    public void BeginContent(string title, FrameworkElement content, Action stop)
    {
        Begin(title, 720);
        SetLogVisible(false);
        CustomHost.Content = content;
        CustomHost.Visibility = Visibility.Visible;
        SetCancel(L.T("Стоп"), stop);
    }

    public void SetStatus(string text) => OnUi(() => StatusText.Text = text);

    public void Log(LogKind kind, string text) => OnUi(() =>
    {
        var (glyph, brush) = kind switch
        {
            LogKind.Success => (GlyphOk, "B.Success"),
            LogKind.Warning => (GlyphWarn, "B.MatchBorder"),
            LogKind.Error => (GlyphError, "B.Danger"),
            _ => (GlyphInfo, "B.TextMuted"),
        };
        var entry = new LogEntry(glyph, (Brush)FindResource(brush), text);
        _log.Add(entry);
        LogList.ScrollIntoView(entry);
    });

    /// <summary>Очищает журнал операции (например, чтобы показать итоговый список).</summary>
    public void ClearLog() => OnUi(() => _log.Clear());

    /// <summary>Показывает или скрывает журнал (во время длительной операции виден только прогресс).</summary>
    public void SetLogVisible(bool visible) => OnUi(() => LogBorder.Visibility = visible ? Visibility.Visible : Visibility.Collapsed);

    /// <summary>Кнопка прерывания ожидания (например «Не ждать деинсталлятор»).</summary>
    public void SetCancel(string text, Action onCancel)
    {
        _secondaryAction = onCancel;
        SecondaryButton.Content = text;
        SecondaryButton.Visibility = Visibility.Visible;
    }

    public void ClearCancel()
    {
        _secondaryAction = null;
        SecondaryButton.Visibility = Visibility.Collapsed;
    }

    /// <summary>Основная кнопка с собственным действием во время операции (например «Продолжить в фоне»).</summary>
    public void SetPrimaryAction(string text, Action action)
    {
        _primaryAction = action;
        PrimaryButton.Content = text;
        PrimaryButton.Style = (Style)FindResource("PrimaryButton");
        PrimaryButton.Visibility = Visibility.Visible;
    }

    /// <summary>Подпись слева внизу окна.</summary>
    public void SetFooter(string text) => OnUi(() =>
    {
        FooterText.Text = text;
        FooterText.ToolTip = string.IsNullOrEmpty(text) ? null : text;
    });

    /// <summary>Вопрос посреди операции.</summary>
    public async Task<bool> AskAsync(string message, string yes, string no, bool danger = false)
    {
        Spin.Visibility = Visibility.Collapsed;
        SetIcon(GlyphWarn, "B.MatchBorder");
        ShowMessage(message);
        ShowButtons(yes, no, danger);
        var ok = await WaitAnswerAsync();
        MessageText.Visibility = Visibility.Collapsed;
        HideButtons();
        ResultIcon.Visibility = Visibility.Collapsed;
        Spin.Visibility = Visibility.Visible;
        return ok;
    }

    /// <summary>Список с флажками. Возвращает отмеченные элементы или null, если пользователь отказался.</summary>
    public async Task<List<ChoiceItem>?> ChooseAsync(string message, IEnumerable<ChoiceItem> items, string yes, string no, bool danger = true)
    {
        _choices.Clear();
        foreach (var i in items) _choices.Add(i);

        Spin.Visibility = Visibility.Collapsed;
        SetIcon("", "B.Accent");
        ShowMessage(message);
        LogBorder.Visibility = Visibility.Collapsed;
        ChoiceBorder.Visibility = Visibility.Visible;
        ShowButtons(yes, no, danger);

        var ok = await WaitAnswerAsync();

        ChoiceBorder.Visibility = Visibility.Collapsed;
        LogBorder.Visibility = Visibility.Visible;
        MessageText.Visibility = Visibility.Collapsed;
        HideButtons();
        ResultIcon.Visibility = Visibility.Collapsed;
        Spin.Visibility = Visibility.Visible;
        return ok ? _choices.Where(c => c.IsChecked).ToList() : null;
    }

    /// <summary>Завершает операцию: показывает итог и ждёт нажатия «Закрыть».</summary>
    public async Task FinishAsync(bool success, string summary, bool warning = false)
    {
        ClearCancel();
        _primaryAction = null;
        SetFooter("");
        Spin.Visibility = Visibility.Collapsed;
        if (success && !warning) SetIcon("", "B.Success");
        else if (success) SetIcon(GlyphWarn, "B.MatchBorder");
        else SetIcon("", "B.Danger");
        StatusText.Text = summary;
        PrimaryButton.Content = L.T("Закрыть");
        PrimaryButton.Style = (Style)FindResource("PrimaryButton");
        PrimaryButton.Visibility = Visibility.Visible;
        SecondaryButton.Visibility = Visibility.Collapsed;
        await WaitAnswerAsync();
        Hide();
    }

    public void Hide()
    {
        _answer?.TrySetResult(false);
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120));
        fade.Completed += (_, _) =>
        {
            if (Root.Opacity == 0) Visibility = Visibility.Collapsed;
        };
        Root.BeginAnimation(OpacityProperty, fade);
    }

    // ---------------- Внутреннее ----------------

    private void ShowCard()
    {
        Card.MaxHeight = Math.Max(360, HostSize.Height - 60);
        if (Visibility == Visibility.Visible && Root.Opacity > 0.99) return;
        Visibility = Visibility.Visible;
        var duration = TimeSpan.FromMilliseconds(160);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
        CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease });
        CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease });
        Focus();
    }

    /// <summary>Размер области, которую перекрывает окно (до первого показа ActualWidth равен 0).</summary>
    private Size HostSize => Parent is FrameworkElement p && p.ActualWidth > 0
        ? new Size(p.ActualWidth, p.ActualHeight)
        : new Size(ActualWidth, ActualHeight);

    private void Reset()
    {
        _answer?.TrySetResult(false);
        _secondaryAction = null;
        _primaryAction = null;
        FooterText.Text = "";
        FooterText.ToolTip = null;
        Card.Width = 600;
        CustomHost.Content = null;
        CustomHost.Visibility = Visibility.Collapsed;
        Spin.Visibility = Visibility.Collapsed;
        ResultIcon.Visibility = Visibility.Collapsed;
        StatusText.Text = "";
        MessageText.Visibility = Visibility.Collapsed;
        LogBorder.Visibility = Visibility.Collapsed;
        ChoiceBorder.Visibility = Visibility.Collapsed;
        HideButtons();
    }

    private void SetIcon(string glyph, string brushKey)
    {
        ResultIcon.Text = glyph;
        ResultIcon.Foreground = (Brush)FindResource(brushKey);
        ResultIcon.Visibility = Visibility.Visible;
    }

    private void ShowMessage(string message)
    {
        MessageText.Text = message;
        MessageText.Visibility = Visibility.Visible;
    }

    private void ShowButtons(string primary, string secondary, bool danger)
    {
        _secondaryAction = null;
        _primaryAction = null;
        PrimaryButton.Content = primary;
        PrimaryButton.Style = (Style)FindResource(danger ? "DangerButton" : "PrimaryButton");
        PrimaryButton.Visibility = Visibility.Visible;
        SecondaryButton.Content = secondary;
        SecondaryButton.Visibility = Visibility.Visible;
    }

    private void HideButtons()
    {
        PrimaryButton.Visibility = Visibility.Collapsed;
        SecondaryButton.Visibility = Visibility.Collapsed;
    }

    private Task<bool> WaitAnswerAsync()
    {
        _answer = new TaskCompletionSource<bool>();
        return _answer.Task;
    }

    private void Primary_Click(object sender, RoutedEventArgs e)
    {
        if (_primaryAction is { } action) { action(); return; }
        _answer?.TrySetResult(true);
    }

    private void Secondary_Click(object sender, RoutedEventArgs e)
    {
        if (_secondaryAction is { } action)
        {
            SecondaryButton.IsEnabled = false;
            action();
            SecondaryButton.IsEnabled = true;
            ClearCancel();
            return;
        }
        _answer?.TrySetResult(false);
    }

    private void OnUi(Action action)
    {
        if (Dispatcher.CheckAccess()) action();
        else Dispatcher.BeginInvoke(action);
    }
}

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using FullUtilities.Core.Localization;
using FullUtilities.Services;

namespace FullUtilities.Core;

/// <summary>
/// Локализация. Ключ — русский текст, перевод — в <see cref="En"/>.
///   L.T("Текст")                — перевод строки;
///   L.F("Найдено: {0}", n)       — перевод шаблона с подстановкой.
/// Тексты из XAML переводятся автоматически при загрузке элементов (<see cref="RegisterXamlTranslation"/>).
/// Нет перевода — показывается русский текст, а ключ попадает в лог (событие «loc.missing»).
/// </summary>
public static class L
{
    private static readonly HashSet<string> Missing = [];

    public static bool IsEnglish { get; private set; }

    /// <summary>Значение Tag, запрещающее автоматический перевод элемента (например, названия языков).</summary>
    public const string NoTranslate = "NoTranslate";

    /// <summary>Название русского языка на нём самом (не переводится).</summary>
    public const string RussianName = "Русский";

    public static string Language => IsEnglish ? "en" : "ru";

    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("ru-RU");

    public static void Init()
    {
        IsEnglish = AppSettings.Load().Language == "en";
        Culture = CultureInfo.GetCultureInfo(IsEnglish ? "en-US" : "ru-RU");
    }

    /// <summary>Смена языка «на лету» (используется мастером установки, где окна строятся из кода).</summary>
    public static void SetLanguage(string language)
    {
        IsEnglish = language == "en";
        Culture = CultureInfo.GetCultureInfo(IsEnglish ? "en-US" : "ru-RU");
    }

    public static string T(string ru)
    {
        if (!IsEnglish || string.IsNullOrEmpty(ru)) return ru;
        if (En.Strings.TryGetValue(ru, out var en)) return en;
        if (ContainsCyrillic(ru)) ReportMissing(ru);
        return ru;
    }

    public static string F(string ru, params object?[] args) => string.Format(Culture, T(ru), args);

    private static bool ContainsCyrillic(string s)
    {
        foreach (var c in s) if (c is >= 'А' and <= 'я' or 'ё' or 'Ё') return true;
        return false;
    }

    private static void ReportMissing(string key)
    {
        lock (Missing)
            if (!Missing.Add(key)) return;
        AppLog.Write(LogLevel.Warning, "loc.missing", "No English translation: " + key);
    }

    // ---------------- Автоматический перевод XAML ----------------

    public static void RegisterXamlTranslation()
    {
        if (!IsEnglish) return;
        // Loaded рассылается не всем элементам (только тем, у кого есть свой обработчик),
        // а SizeChanged получает каждый элемент при первой раскладке и при появлении на экране.
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.SizeChangedEvent,
            new SizeChangedEventHandler((s, _) => Translate((FrameworkElement)s)), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) => Translate((FrameworkElement)s)), handledEventsToo: true);
    }

    private static void Translate(FrameworkElement e)
    {
        if (e.Tag is NoTranslate) return;
        switch (e)
        {
            case TextBlock tb:
                TranslateTextBlock(tb);
                break;
            case HeaderedItemsControl h when h.Header is string hs && !IsBound(h, HeaderedItemsControl.HeaderProperty):
                h.Header = T(hs);
                break;
            case ContentControl c when c.Content is string cs && !IsBound(c, ContentControl.ContentProperty):
                c.Content = T(cs);
                break;
            case TextBox box when box.Tag is string tag:
                box.Tag = T(tag);
                break;
        }
        if (e.ToolTip is string tip && !IsBound(e, FrameworkElement.ToolTipProperty)) e.ToolTip = T(tip);
    }

    private static void TranslateTextBlock(TextBlock tb)
    {
        if (IsBound(tb, TextBlock.TextProperty)) return;
        var runs = tb.Inlines.OfType<Run>().ToList();
        if (runs.Count > 1 || runs.Any(r => IsBound(r, Run.TextProperty)))
        {
            foreach (var r in runs.Where(r => !IsBound(r, Run.TextProperty))) r.Text = T(r.Text);
            return;
        }
        if (!string.IsNullOrEmpty(tb.Text)) tb.Text = T(tb.Text);
    }

    private static bool IsBound(DependencyObject d, DependencyProperty p) => BindingOperations.IsDataBound(d, p);
}

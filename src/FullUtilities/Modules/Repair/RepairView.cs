using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using FullUtilities.Core;

namespace FullUtilities.Modules.Repair;

/// <summary>
/// Раздел «Ремонт ПК»: карточки функций диагностики и восстановления.
/// Новая функция — строка в <see cref="Tools"/> и метод в <see cref="RepairActions"/>.
/// </summary>
public sealed class RepairView : ScrollViewer
{
    private sealed record Tool(string Glyph, string Title, string Description, string Duration, string Button, Func<RepairActions, Task> Run);

    private static readonly Tool[] Tools =
    [
        new("", L.T("Проверка системных файлов"),
            L.T("Проверяет системные файлы Windows (SFC) и показывает список повреждённых. Восстановление — по вашему решению, при необходимости вместе с образом Windows (DISM)."),
            L.T("10–20 минут"), L.T("Проверить"), a => a.SystemFilesAsync()),
        new("", L.T("Восстановление образа Windows"),
            L.T("Чинит хранилище компонентов Windows, из которого восстанавливаются системные файлы (DISM). Запускайте, если проверка системных файлов не смогла всё исправить. Нужен интернет."),
            L.T("10–40 минут"), L.T("Восстановить"), a => a.WindowsImageAsync()),
        new("", L.T("Проверка дисков на ошибки"),
            L.T("Проверяет выбранные диски — локальные, флешки и внешние — на ошибки файловой системы без перезагрузки (CHKDSK) и предлагает исправить найденные."),
            L.T("1–10 минут"), L.T("Проверить"), a => a.DiskCheckAsync()),
        new("", L.T("Восстановление удалённых файлов"),
            L.T("Показывает файлы в Корзине: откуда удалены, когда и сколько весят. Выбранные файлы возвращаются на прежнее место."),
            L.T("сразу"), L.T("Открыть"), a => a.RecycleBinAsync()),
        new("", L.T("Поиск неработающих ярлыков"),
            L.T("Находит ярлыки на рабочем столе и в меню «Пуск», которые ведут к удалённым программам и файлам, и убирает их."),
            L.T("до минуты"), L.T("Найти"), a => a.BrokenShortcutsAsync()),
        new("", L.T("Проверка целостности игр и программ"),
            L.T("Проверяет выбранную папку игры или программы: нечитаемые (повреждённые) файлы, пустые и испорченные исполняемые файлы, повреждённые архивы."),
            L.T("зависит от размера"), L.T("Выбрать папку"), a => a.FolderIntegrityAsync()),
        new("", L.T("Неисправности интерфейса и устройств"),
            L.T("Находит устройства с ошибками драйверов, проверяет Проводник (панель задач, рабочий стол) и предлагает исправления: перезапуск Проводника, сброс кэша значков и эскизов."),
            L.T("до минуты"), L.T("Диагностика"), a => a.InterfaceAsync()),
        new("", L.T("Исправление сети"),
            L.T("Сбрасывает кэш DNS, настройки Winsock и стек TCP/IP — помогает, когда интернет подключён, но сайты не открываются. Потребуется перезагрузка."),
            L.T("до минуты"), L.T("Исправить"), a => a.NetworkAsync()),
        new("", L.T("Очистка временных файлов"),
            L.T("Удаляет временные файлы Windows и программ, которые накапливаются и занимают место. Занятые файлы пропускаются."),
            L.T("до пары минут"), L.T("Очистить"), a => a.TempCleanupAsync()),
    ];

    private readonly RepairActions _actions;

    public RepairView(IAppHost host)
    {
        _actions = new RepairActions(host);
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        var res = Application.Current.Resources;

        var root = new StackPanel { Margin = new Thickness(24, 20, 22, 24) };
        root.Children.Add(new TextBlock { Text = L.T("Ремонт ПК"), FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = (Brush)res["B.Text"] });
        root.Children.Add(new TextBlock
        {
            Text = L.T("Диагностика и восстановление Windows: системные файлы, диск, удалённые файлы, ярлыки, игры и программы, интерфейс, сеть. Все функции используют встроенные средства Windows."),
            Foreground = (Brush)res["B.TextDim"], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 18),
        });

        var grid = new UniformGrid { Columns = 2 };
        SizeChanged += (_, e) => grid.Columns = e.NewSize.Width < 790 ? 1 : 2;
        foreach (var t in Tools) grid.Children.Add(BuildCard(t, res));
        root.Children.Add(grid);
        Content = root;
    }

    private UIElement BuildCard(Tool t, ResourceDictionary res)
    {
        var panel = new DockPanel();

        var bottom = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        var button = new Button { Style = (Style)res["PrimaryButton"], Content = L.T(t.Button), Padding = new Thickness(16, 6, 16, 6) };
        button.Click += async (_, _) => await t.Run(_actions);
        DockPanel.SetDock(button, Dock.Right);
        bottom.Children.Add(button);
        var duration = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        duration.Children.Add(new TextBlock
        {
            Text = "", FontFamily = (FontFamily)res["F.Icons"], FontSize = 12,
            Foreground = (Brush)res["B.TextMuted"], VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0),
        });
        duration.Children.Add(new TextBlock { Text = L.T(t.Duration), Foreground = (Brush)res["B.TextMuted"], FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center });
        bottom.Children.Add(duration);
        panel.Children.Add(bottom);

        var head = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        var icon = new Grid { Width = 40, Height = 40 };
        icon.Children.Add(new Border { CornerRadius = new CornerRadius(20), Background = (Brush)res["B.Accent"], Opacity = 0.14 });
        icon.Children.Add(new TextBlock
        {
            Text = t.Glyph, FontFamily = (FontFamily)res["F.Icons"], FontSize = 18, Foreground = (Brush)res["B.Accent"],
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        head.Children.Add(icon);
        head.Children.Add(new TextBlock
        {
            Text = L.T(t.Title), FontSize = 16.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)res["B.Text"],
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(head);

        panel.Children.Add(new TextBlock
        {
            Text = L.T(t.Description), TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 19,
            Foreground = (Brush)res["B.TextDim"], Margin = new Thickness(0, 12, 0, 0),
        });

        return new Border { Style = (Style)res["Card"], Padding = new Thickness(18, 16, 18, 16), Margin = new Thickness(0, 0, 12, 12), Child = panel };
    }
}

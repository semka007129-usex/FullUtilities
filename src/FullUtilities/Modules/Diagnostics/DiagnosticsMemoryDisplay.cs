using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using FullUtilities.UI;

namespace FullUtilities.Modules.Diagnostics;

internal sealed partial class DiagnosticsView
{
    private void MemoryPanel(Report report)
    {
        var ram = report.Device.Handle as Ram.Inventory;
        var info = Card(L.T("Память при последнем обновлении"));
        if (ram != null && ram.Total > 0 && ram.Available <= ram.Total)
        {
            double used = ram.Total - ram.Available;
            var totals = new UniformGrid { Columns = 3 };
            foreach (var (label, amount, brush) in new[]
            {
                (L.T("Доступно системе"), (double)ram.Total, "B.Text"),
                (L.T("Занято"), used, "B.NavViolet"),
                (L.T("Доступно сейчас"), (double)ram.Available, "B.NavTeal")
            })
                totals.Children.Add(new StackPanel
                {
                    Children = { Text(label, "B.TextDim", 11.5), Text($"{amount / 1073741824:N1} GiB", brush, 17, true) }
                });
            info.Children.Add(totals);
            var usage = new Grid { Height = 8, Margin = new Thickness(0,8,0,2) };
            usage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(used/ram.Total, GridUnitType.Star) });
            usage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((double)ram.Available/ram.Total, GridUnitType.Star) });
            usage.Children.Add(new Border { Background = Theme.Brush("B.NavViolet"), CornerRadius = new(3,0,0,3) });
            var free = new Border { Background = Theme.Brush("B.NavTeal"), CornerRadius = new(0,3,3,0) };
            Grid.SetColumn(free,1);
            usage.Children.Add(free);
            info.Children.Add(usage);
        }
        else info.Children.Add(Text(ram == null ? report.Device.Readings : L.T("Показания Windows недоступны."), "B.TextDim"));

        var checks = Card(L.T("Проверка буфера процесса"));
        var actions = new WrapPanel();
        actions.Children.Add(ActionButton(L.T("Быстрая · 4 шаблона"), async () => await Run([report], Mode.Quick), true));
        actions.Children.Add(ActionButton(L.T("Расширенная · 12 шаблонов"), async () => await Run([report], Mode.ExtendedMemory)));
        checks.Children.Add(actions);
        checks.Children.Add(Text(L.T("До 64 MiB в быстром режиме или 128 MiB в расширенном, не более 1/16 доступной памяти. Проверяется только выделенный буфер. По ошибке в нём нельзя определить неисправный модуль."), "B.TextDim", 12));
        var details = new Expander
        {
            Header = L.T("Как проверяются данные"), Margin = new Thickness(0,6,0,0), Foreground = Theme.Brush("B.Text"),
            Content = Text(L.T("Быстрая проверка записывает и сверяет чередующиеся биты, индекс слова и его инверсию. Расширенная добавляет нули, единицы, сдвиг одного бита, чередование байтов и перемешанные индексы с инверсией."), "B.TextDim", 12)
        };
        checks.Children.Add(details);

        var inventory = Card(L.T("Установленные модули · SMBIOS"));
        if (ram == null || ram.Modules.Length == 0)
        {
            inventory.Children.Add(Text(L.T("Данные модулей SMBIOS недоступны."), "B.TextDim"));
            return;
        }
        var modules = new UniformGrid { Columns = Math.Min(2, ram.Modules.Length) };
        modules.SizeChanged += (_, e) => modules.Columns = e.NewSize.Width < 620 || ram.Modules.Length == 1 ? 1 : 2;
        inventory.Children.Add(modules);
        int index = 0;
        foreach (var m in ram.Modules)
        {
            var panel = new StackPanel();
            var top = new DockPanel();
            var diagram = DimmImage();
            SetDock(diagram, Dock.Right);
            top.Children.Add(diagram);
            var slot = Text($"#{++index}   {m.Slot}", "B.Text", 13, true);
            slot.VerticalAlignment = VerticalAlignment.Center;
            top.Children.Add(slot);
            panel.Children.Add(top);
            panel.Children.Add(Fields(m.Fields()));
            modules.Children.Add(new Border
            {
                Margin = new Thickness(0,0,6,6), CornerRadius = new(6), BorderThickness = new(1),
                BorderBrush = Theme.Brush("B.Border"), Padding = new(6), Child = panel
            });
        }
        inventory.Children.Add(Text(L.T("Изображения условные. Число микросхем и свободных слотов не определяется."), "B.TextDim", 11.5));
    }

    private static Image DimmImage()
    {
        var graphic = new DrawingGroup();
        using (var dc = graphic.Open())
        {
            dc.DrawRoundedRectangle(Theme.Brush("B.NavGreen"), null, new Rect(0,0,116,29), 3, 3);
            dc.DrawRectangle(Theme.Brush("B.NavShade"), null, new Rect(0,20,116,7));
            for (int i = 0; i < 28; i++)
                if (i != 12) dc.DrawRectangle(Theme.Brush("B.NavGold"), null, new Rect(3+i*4,25,2.4,6));
            for (int i = 0; i < 8; i++)
            {
                dc.DrawRoundedRectangle(Theme.Brush("B.PixelBlack"), null, new Rect(4+i*13+(i>=4?6:0),4,11,16), 1, 1);
                dc.DrawRectangle(Theme.Brush("B.NavGlint"), null, new Rect(5+i*13+(i>=4?6:0),5,9,1));
            }
        }
        graphic.Freeze();
        return new Image { Width = 146, Height = 40, Margin = new Thickness(6,4,4,9), Source = new DrawingImage(graphic) };
    }

    private void MonitorPanel(Report report)
    {
        var device = report.Device;
        var info = Card();
        var row = new DockPanel();
        var edid = ActionButton(L.T("Проверить EDID"), async () => await Run([report], Mode.Quick));
        edid.VerticalAlignment = VerticalAlignment.Center;
        SetDock(edid, Dock.Right);
        row.Children.Add(edid);
        row.Children.Add(Text(device.Readings));
        info.Children.Add(row);

        var gallery = Card(L.T("Ручная проверка на весь экран"));
        gallery.Children.Add(Text(L.T("Нажмите на образец для запуска на выбранном экране. Пиксели оцениваете вы. Изображения меняются только вручную."), "B.TextDim", 12));
        var choices = new UniformGrid { Columns = 4, Margin = new Thickness(0,8,0,2) };
        choices.SizeChanged += (_, e) => choices.Columns = e.NewSize.Width < 450 ? 2 : e.NewSize.Width < 610 ? 3 : 4;
        gallery.Children.Add(choices);
        var hint = Text("", "B.NavTeal", 12);
        hint.MinHeight = 38;
        foreach (var pattern in Enum.GetValues<ScreenTest>())
        {
            var title = DisplayPattern.Title(pattern);
            var button = ActionButton(title, () =>
            {
                report.Result = Displays.Show(_host.Window, device, pattern);
                report.LastMode = Mode.Screen;
                report.Finished = DateTime.Now;
                report.Runs.Insert(0, $"{report.Finished:T}    {L.T("Ручная проверка на весь экран")}    ·    {report.Result.Text}");
                if (report.Runs.Count > 30) report.Runs.RemoveAt(30);
                Select(_page);
            });
            button.Style = (Style)FindResource("PanelRowButton");
            button.Padding = new Thickness(5);
            button.Margin = new Thickness(1);
            AutomationProperties.SetName(button, title);
            var caption = Text(title, "B.Text", 11.5, true);
            caption.Margin = new Thickness(0,4,0,0);
            var preview = new Border
            {
                Height = 48, BorderThickness = new(1), BorderBrush = Theme.Brush("B.BorderStrong"),
                Child = new DisplayPattern(pattern) { ClipToBounds = true }
            };
            button.Content = new StackPanel { Children = { preview, caption } };
            void Explain() => hint.Text = title + "   ·   " + DisplayPattern.Hint(pattern);
            button.MouseEnter += (_,_) => Explain();
            button.GotKeyboardFocus += (_,_) => Explain();
            if (pattern == ScreenTest.Black) Explain();
            choices.Children.Add(button);
        }
        gallery.Children.Add(hint);
        gallery.Children.Add(Text(DisplayPattern.Keys, "B.TextDim", 12));

        var notes = Card(L.F("Ручные отметки · {0} / 100", Displays.Marks(device).Count));
        notes.Children.Add(Text(L.T("Координаты в пикселях от верхнего левого угла (0, 0). Отметки хранятся до обновления списка устройств."), "B.TextDim", 12));
        if (Displays.Marks(device).Count == 0) return;
        notes.Children.Add(Text(Displays.DescribeMarks(device)));
        var clear = ActionButton(L.T("Очистить отметки"), () => { Displays.ClearMarks(device); Select(_page); });
        clear.HorizontalAlignment = HorizontalAlignment.Left;
        notes.Children.Add(clear);
    }
}

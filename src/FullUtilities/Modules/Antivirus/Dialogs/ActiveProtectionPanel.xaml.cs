using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FullUtilities.Core;
using FullUtilities.Services.Security;

namespace FullUtilities.Modules.Antivirus.Dialogs;

/// <summary>Окно «Активная защита»: функции фоновой защиты с переключателями.</summary>
public partial class ActiveProtectionPanel : UserControl
{
    private sealed record Feature(string Glyph, string Title, string Description,
        Func<ProtectionSettings, bool> Get, Action<ProtectionSettings, bool> Set);

    /// <summary>Функции активной защиты. Новая функция = новая строка здесь + обработка в <see cref="ProtectionAgent"/>.</summary>
    private static readonly Feature[] Features =
    [
        new("", L.T("Проверка загрузок браузера"),
            L.T("Каждый скачанный файл в папке «Загрузки» сразу проверяется на вирусы. При угрозе — предупреждение, файл попадает в «Уровень угрозы»."),
            s => s.DownloadsGuard, (s, v) => s.DownloadsGuard = v),
        new("", L.T("Фоновая проверка компьютера"),
            L.T("Компьютер сам периодически проверяется в фоне (быстрая проверка), даже если программа закрыта."),
            s => s.BackgroundScan, (s, v) => s.BackgroundScan = v),
        new("", L.T("Контроль автозагрузки"),
            L.T("Предупреждает, когда какая-либо программа добавляет себя в автозапуск Windows — так часто поступают вирусы."),
            s => s.AutorunGuard, (s, v) => s.AutorunGuard = v),
        new("", L.T("Проверка флешек и внешних дисков"),
            L.T("Подключённая флешка или внешний диск автоматически проверяется на вирусы."),
            s => s.UsbGuard, (s, v) => s.UsbGuard = v),
        new("", L.T("Слежение за угрозами в реальном времени"),
            L.T("Сообщает о каждой новой угрозе, которую заблокировала защита Windows, — с названием и расположением."),
            s => s.ThreatAlerts, (s, v) => s.ThreatAlerts = v),
    ];

    private static readonly int[] Intervals = [1, 3, 6, 12, 24];

    private readonly IAppHost _host;
    private readonly ProtectionSettings _settings = ProtectionSettings.Load();
    private StackPanel? _intervalRow;
    private bool _applying;

    public ActiveProtectionPanel(IAppHost host)
    {
        _host = host;
        InitializeComponent();
        Scroller.MaxHeight = Math.Max(300, host.Window.ActualHeight - 240);

        foreach (var f in Features)
        {
            var extra = ReferenceEquals(f, Features[1]) ? BuildIntervalRow() : null; // «Фоновая проверка» — с выбором интервала
            FeatureList.Children.Add(BuildRow(f.Glyph, f.Title, f.Description, f.Get(_settings), v =>
            {
                f.Set(_settings, v);
                if (extra is not null) extra.IsEnabled = v;
            }, extra));
        }
        NotificationList.Children.Add(BuildRow("", L.T("Уведомления на ПК"),
            L.T("Всплывающие уведомления Windows о найденных угрозах и о завершении проверок."),
            _settings.Notifications, v => _settings.Notifications = v, null));

        Loaded += async (_, _) => await UpdateStateAsync();
    }

    private StackPanel BuildIntervalRow()
    {
        _intervalRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), IsEnabled = _settings.BackgroundScan };
        _intervalRow.Children.Add(new TextBlock
        {
            Text = L.T("Как часто:"), Foreground = (Brush)FindResource("B.TextMuted"), FontSize = 13.5,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        });
        foreach (var h in Intervals)
        {
            var chip = new RadioButton
            {
                Style = (Style)FindResource("Chip"),
                GroupName = "BgInterval",
                Content = h == 1 ? L.T("каждый час") : h == 24 ? L.T("раз в сутки") : L.F("каждые {0} ч", h),
                IsChecked = _settings.BackgroundScanHours == h,
            };
            chip.Checked += async (_, _) =>
            {
                _settings.BackgroundScanHours = h;
                await ApplyAsync();
            };
            _intervalRow.Children.Add(chip);
        }
        return _intervalRow;
    }

    private FrameworkElement BuildRow(string glyph, string title, string description, bool value, Action<bool> onChange, FrameworkElement? extra)
    {
        var grid = new Grid { Margin = new Thickness(14, 12, 14, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new TextBlock
        {
            Text = glyph, FontFamily = (FontFamily)FindResource("F.Icons"), FontSize = 18,
            Foreground = (Brush)FindResource("B.Accent"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 16, 0),
        });

        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("B.Text") });
        text.Children.Add(new TextBlock
        {
            Text = description, FontSize = 13.5, TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("B.TextDim"), Margin = new Thickness(0, 3, 0, 0),
        });
        if (extra is not null) text.Children.Add(extra);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var toggle = new CheckBox
        {
            Style = (Style)FindResource("ToggleSwitch"), IsChecked = value,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 2, 0, 0),
        };
        toggle.Click += async (_, _) =>
        {
            onChange(toggle.IsChecked == true);
            await ApplyAsync();
        };
        Grid.SetColumn(toggle, 2);
        grid.Children.Add(toggle);
        return grid;
    }

    private async Task ApplyAsync()
    {
        if (_applying) return;
        _applying = true;
        try
        {
            StateText.Text = L.T("Применение настроек…");
            await ProtectionManager.ApplyAsync(_settings);
            await Task.Delay(1500); // агенту нужно время, чтобы запуститься или завершиться
            await UpdateStateAsync();
        }
        catch (Exception ex) { StateText.Text = L.T("Не удалось применить настройки: ") + ex.Message; }
        finally { _applying = false; }
    }

    private async Task UpdateStateAsync()
    {
        var running = ProtectionManager.AgentRunning;
        var task = await ProtectionManager.TaskExistsAsync();
        var count = _settings.EnabledCount;
        if (count == 0)
        {
            StateText.Text = L.T("Активная защита выключена. Включите нужные функции ниже.");
            StateDot.Fill = (Brush)FindResource("B.TextMuted");
        }
        else if (running)
        {
            StateText.Text = L.F("Активная защита работает · включено функций: {0} из {1}", count, Features.Length) +
                             (task ? L.T(" · запускается вместе с Windows") : L.T(" · автозапуск не настроен"));
            StateDot.Fill = (Brush)FindResource(task ? "B.Success" : "B.MatchBorder");
        }
        else
        {
            StateText.Text = L.T("Функции включены, но служба защиты не запущена. Переключите любую функцию, чтобы перезапустить.");
            StateDot.Fill = (Brush)FindResource("B.Danger");
        }
        _host.SetStatus(StateText.Text);
    }
}

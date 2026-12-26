using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using FullUtilities.Core;
using FullUtilities.Services;
using FullUtilities.UI.Controls;

namespace FullUtilities;

public partial class MainWindow : Window, IAppHost
{
    private const double SidebarWidth = 284;

    private readonly AppSettings _settings = AppSettings.Load();
    private readonly Dictionary<string, FrameworkElement> _views = [];
    private readonly Dictionary<string, RadioButton> _navButtons = [];
    private IUtilityModule? _current;
    private bool _sidebarCollapsed;

    // Состояние окна до перехода в полноэкранный режим
    private bool _fullScreen;
    private WindowState _prevState;
    private WindowStyle _prevStyle;
    private ResizeMode _prevResize;

    public MainWindow()
    {
        InitializeComponent();

        var version = typeof(MainWindow).Assembly.GetName().Version;
        VersionText.Text = $"FullUtilities {version?.ToString(3)}";
        AdminText.Text = SelfManager.IsAdministrator ? L.T("● Права администратора") : L.T("● Без прав администратора");
        AdminText.Foreground = (Brush)FindResource(SelfManager.IsAdministrator ? "B.Success" : "B.MatchBorder");

        RestoreWindowBounds();
        BuildNavigation();
        SetSidebar(_settings.SidebarCollapsed, animate: false);

        SourceInitialized += (_, _) => ApplyTitleBarColors();
        Loaded += (_, _) =>
        {
            var start = ModuleRegistry.All.FirstOrDefault(m => m.Id == _settings.LastModule && m.IsAvailable)
                        ?? ModuleRegistry.All.First(m => m.IsAvailable);
            _navButtons[start.Id].IsChecked = true;
            // Если активная защита включена, но агент не работает (например, после обновления) — запускаем
            _ = Services.Security.ProtectionManager.EnsureAsync();
        };
    }

    // ---------------- IAppHost ----------------

    Window IAppHost.Window => this;
    public OperationOverlay Overlay => OverlayControl;
    public void SetStatus(string text) => Dispatcher.BeginInvoke(() => StatusText.Text = text);

    // ---------------- Навигация ----------------

    private void BuildNavigation()
    {
        foreach (var module in ModuleRegistry.All)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock { Text = module.Title, VerticalAlignment = VerticalAlignment.Center });
            if (module.Badge is not null)
            {
                content.Children.Add(new Border
                {
                    Margin = new Thickness(8, 0, 0, 0),
                    Padding = new Thickness(6, 1, 6, 2),
                    CornerRadius = new CornerRadius(4),
                    Background = UI.Theme.Brush("B.Control"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = module.Badge, FontSize = 12 },
                });
            }

            var button = new RadioButton
            {
                Style = (Style)FindResource("NavButton"),
                Tag = UI.NavigationIcons.Create(module.Id),
                Content = content,
                IsEnabled = module.IsAvailable,
                ToolTip = module.IsAvailable ? null : L.T("Раздел в разработке"),
            };
            ToolTipService.SetShowOnDisabled(button, true);
            button.Checked += (_, _) => Navigate(module);
            if (module.IsTool)
            {
                button.Height = 38;
                button.Margin = new Thickness(-4, 0, -4, 0);
            }
            _navButtons[module.Id] = button;
            (module.IsTool ? ToolsPanel : NavPanel).Children.Add(button);
        }

        // Кнопки открытия системных консолей Windows (работают из любого раздела)
        foreach (var (title, exe) in new[] { ("CMD", "cmd.exe"), ("PowerShell", "powershell.exe") })
        {
            var b = new Button
            {
                Style = (Style)FindResource("NavActionButton"),
                Tag = UI.NavigationIcons.Create(exe),
                Content = title,
                ToolTip = L.F("Открыть {0} с правами администратора", title),
            };
            b.Click += (_, _) => OpenConsole(exe, title);
            ToolsPanel.Children.Add(b);
        }
    }

    /// <summary>
    /// Открывает консоль Windows. Программа работает с правами администратора, поэтому консоль
    /// получает их же; без прав — Windows покажет запрос UAC, при отказе консоль откроется без прав.
    /// </summary>
    private void OpenConsole(string exe, string title)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(exe)
        {
            UseShellExecute = true,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Verb = SelfManager.IsAdministrator ? "" : "runas",
        };
        try
        {
            System.Diagnostics.Process.Start(psi);
            AppLog.Info("console.open", L.F("Открыта консоль {0}{1}", title, SelfManager.IsAdministrator ? L.T(" (администратор)") : ""));
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Пользователь отказался в окне UAC — открываем без прав администратора
            try
            {
                psi.Verb = "";
                System.Diagnostics.Process.Start(psi);
                AppLog.Info("console.open", L.F("Открыта консоль {0} без прав администратора", title));
            }
            catch (Exception ex) { SetStatus(L.F("Не удалось открыть {0}: {1}", title, ex.Message)); }
        }
    }

    private async void Navigate(IUtilityModule module)
    {
        if (_current == module) return;
        _current = module;
        _settings.LastModule = module.Id;
        AppLog.Info("nav", L.F("Открыт раздел «{0}»", module.Title));

        var isNew = !_views.TryGetValue(module.Id, out var view);
        if (isNew)
        {
            view = module.CreateView(this);
            _views[module.Id] = view;
        }

        // Плавное появление раздела
        view!.Opacity = 0;
        ContentHost.Content = view;
        view.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));

        if (isNew && view is IRefreshableView r) await r.RefreshAsync();
    }

    private async Task RefreshCurrentAsync()
    {
        if (Overlay.IsBusy) return;
        if (ContentHost.Content is IRefreshableView r)
        {
            SetStatus(L.T("Обновление…"));
            await r.RefreshAsync();
        }
    }

    // ---------------- Левая панель ----------------

    private void SetSidebar(bool collapsed, bool animate)
    {
        _sidebarCollapsed = collapsed;
        _settings.SidebarCollapsed = collapsed;
        var to = collapsed ? 0 : SidebarWidth;
        if (animate)
        {
            Sidebar.BeginAnimation(WidthProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(280))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
            });
        }
        else
        {
            Sidebar.BeginAnimation(WidthProperty, null);
            Sidebar.Width = to;
        }
        ToggleButton.Content = collapsed ? "" : "";
        ToggleButton.ToolTip = collapsed ? L.T("Показать панель разделов") : L.T("Скрыть панель разделов");
    }

    private void ToggleSidebar_Click(object sender, RoutedEventArgs e) => SetSidebar(!_sidebarCollapsed, animate: true);

    // ---------------- Полноэкранный режим ----------------

    private void ToggleFullScreen()
    {
        if (!_fullScreen)
        {
            _prevState = WindowState;
            _prevStyle = WindowStyle;
            _prevResize = ResizeMode;
            WindowState = WindowState.Normal; // иначе развёрнутое окно не перекроет панель задач
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            _fullScreen = true;
            SetStatus(L.T("Полноэкранный режим — нажмите F11 для выхода"));
        }
        else
        {
            WindowStyle = _prevStyle;
            ResizeMode = _prevResize;
            WindowState = _prevState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
            _fullScreen = false;
            SetStatus(L.T("Готово"));
        }
    }

    private void FullScreen_Click(object sender, RoutedEventArgs e) => ToggleFullScreen();

    protected override async void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.F11) { ToggleFullScreen(); e.Handled = true; }
        else if (e.Key == Key.F5) { e.Handled = true; await RefreshCurrentAsync(); }
        else if (e.Key == Key.B && Keyboard.Modifiers == ModifierKeys.Control && !Overlay.IsBusy)
        {
            SetSidebar(!_sidebarCollapsed, animate: true);
            e.Handled = true;
        }
    }

    // ---------------- Меню «Файл» и «Управление» ----------------

    private void TopMenu_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var menu = button.ContextMenu!;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.VerticalOffset = 2;
        menu.IsOpen = true;
    }

    private void ShowAppFolder_Click(object sender, RoutedEventArgs e) => ShellHelper.Open(SelfManager.ExePath, select: true);

    private void CreateShortcut_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SelfManager.CreateDesktopShortcut();
            SetStatus(L.T("Ярлык FullUtilities создан на рабочем столе"));
        }
        catch (Exception ex) { SetStatus(L.T("Не удалось создать ярлык: ") + ex.Message); }
    }

    /// <summary>Окно «Обновления» с журналом версий из <see cref="Changelog"/>.</summary>
    private async void Updates_Click(object sender, RoutedEventArgs e)
    {
        if (Overlay.IsBusy) return;
        var stack = new StackPanel();
        foreach (var entry in Changelog.Entries)
        {
            var card = new StackPanel();
            var header = new DockPanel();
            var date = new TextBlock { Text = entry.Date, Foreground = (Brush)FindResource("B.TextMuted"), FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(date, Dock.Right);
            header.Children.Add(date);
            header.Children.Add(new TextBlock
            {
                Text = L.F("Версия {0} — {1}", entry.Version, entry.Title),
                FontSize = 16.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource(entry == Changelog.Entries[0] ? "B.Accent" : "B.Text"),
            });
            card.Children.Add(header);
            foreach (var change in entry.Changes)
            {
                var row = new Grid { Margin = new Thickness(0, 6, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.Children.Add(new TextBlock { Text = "•", Foreground = (Brush)FindResource("B.Accent") });
                var text = new TextBlock { Text = change, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("B.TextDim"), LineHeight = 19 };
                Grid.SetColumn(text, 1);
                row.Children.Add(text);
                card.Children.Add(row);
            }
            stack.Children.Add(new Border
            {
                Style = (Style)FindResource("Card"),
                Padding = new Thickness(18, 14, 18, 14),
                Margin = new Thickness(0, 0, 6, 12),
                Child = card,
            });
        }

        var version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3);
        await Overlay.ShowContentAsync(L.T("Обновления"), L.F("Установлена версия {0}", version),
            new ScrollViewer { Content = stack, MaxHeight = Math.Max(240, ActualHeight - 260), VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            720, L.T("Закрыть"), "");
    }

    private async void UninstallSelf_Click(object sender, RoutedEventArgs e)
    {
        if (Overlay.IsBusy) return;
        if (SelfManager.IsDevelopmentBuild)
        {
            Overlay.Begin(L.T("Удаление FullUtilities"));
            Overlay.Log(LogKind.Warning, L.F("Запущена отладочная сборка из папки {0}", SelfManager.AppDir));
            await Overlay.FinishAsync(false, L.T("Отладочную сборку нельзя деинсталлировать — запустите опубликованную версию программы"));
            return;
        }

        var ok = await Overlay.ConfirmAsync(L.T("Удалить FullUtilities?"),
            L.F("Будут удалены папка программы ({0}), ярлыки и настройки. Программа закроется.\n\nЭто действие нельзя отменить.", SelfManager.AppDir),
            L.T("Удалить программу"), danger: true);
        if (!ok) return;

        try
        {
            SelfManager.ScheduleSelfUninstall();
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            Overlay.Begin(L.T("Удаление FullUtilities"));
            Overlay.Log(LogKind.Error, ex.Message);
            await Overlay.FinishAsync(false, L.T("Не удалось удалить программу"));
        }
    }

    /// <summary>«Помощь → О программе»: сведения, авторские права и лицензионное соглашение.</summary>
    private async void AboutProgram_Click(object sender, RoutedEventArgs e)
    {
        if (Overlay.IsBusy) return;
        await Overlay.ShowContentAsync(L.T("О программе"), L.T("Сведения, авторские права и лицензия"),
            new UI.AboutProgramPanel(this, Math.Max(260, ActualHeight - 250)), 760, L.T("Закрыть"), "");
    }

    /// <summary>«Помощь → О разработчике».</summary>
    private async void About_Click(object sender, RoutedEventArgs e)
    {
        if (Overlay.IsBusy) return;
        await Overlay.ShowContentAsync(L.T("О разработчике"), L.T("Контакты и обратная связь"), new UI.AboutPanel(this), 560, L.T("Закрыть"), "");
    }

    /// <summary>«Управление → Логи»: журнал событий и отчёт об использовании.</summary>
    private async void Logs_Click(object sender, RoutedEventArgs e)
    {
        if (Overlay.IsBusy) return;
        await Overlay.ShowContentAsync(L.T("Логи"), L.T("Журнал работы программы, действий пользователя и ошибок"),
            new UI.LogsPanel(ActualHeight), 1000, L.T("Закрыть"), "");
    }

    /// <summary>«Управление → Сменить язык». Язык применяется после перезапуска программы.</summary>
    private async void Language_Click(object sender, RoutedEventArgs e)
    {
        if (Overlay.IsBusy) return;
        var chosen = L.Language;
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = L.T("Выберите язык интерфейса. Программа перезапустится, язык сменится во всех разделах, уведомлениях и журнале обновлений."),
            TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("B.TextDim"), Margin = new Thickness(0, 0, 0, 14),
        });
        var options = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (code, title) in new[] { ("ru", L.RussianName), ("en", "English") }) // названия языков не переводятся
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("Chip"), GroupName = "Lang", IsChecked = code == chosen,
                Content = new TextBlock { Text = title, FontSize = 15, Margin = new Thickness(10, 4, 10, 4), Tag = L.NoTranslate },
            };
            rb.Checked += (_, _) => chosen = code;
            options.Children.Add(rb);
        }
        panel.Children.Add(options);
        var apply = new Button
        {
            Style = (Style)FindResource("PrimaryButton"), Content = L.T("Применить и перезапустить"),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 18, 0, 0),
        };
        apply.Click += (_, _) => Overlay.CompleteContent(true);
        panel.Children.Add(apply);

        if (!await Overlay.ShowContentAsync(L.T("Сменить язык"), L.T("Language / Язык"), panel, 540, L.T("Отмена"), "")) return;
        if (chosen == L.Language) { Overlay.Hide(); return; }

        _settings.Language = chosen;
        AppLog.Info("settings.language", L.F("Язык интерфейса изменён на {0}", chosen == "en" ? "English" : L.T("Русский")));
        _restarting = true;
        App.Restart(); // настройки (вместе с языком) сохраняются при закрытии окна
    }

    /// <summary>«Управление → Сменить тему». Тема применяется после перезапуска программы.</summary>
    private async void Theme_Click(object sender, RoutedEventArgs e)
    {
        if (Overlay.IsBusy) return;
        var chosen = UI.Theme.Current;
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = L.T("Выберите оформление программы. Программа перезапустится, тема сменится во всех разделах и окнах."),
            TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("B.TextDim"), Margin = new Thickness(0, 0, 0, 14),
        });
        var options = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (code, title, window, bar, side, text) in new[]
                 {
                     (UI.Theme.Dark, L.T("Тёмная"), "#17181B", "#141518", "#1F2023", "#E8E8EA"),
                     (UI.Theme.Light, L.T("Светлая"), "#F3F4F6", "#FFFFFF", "#FFFFFF", "#1C1D20"),
                 })
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("Chip"), GroupName = "Theme", IsChecked = code == chosen, Margin = new Thickness(0, 0, 12, 0),
                Content = new StackPanel
                {
                    Margin = new Thickness(8),
                    Children = { ThemePreview(window, bar, side, text), new TextBlock { Text = title, FontSize = 15, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Center } },
                },
            };
            rb.Checked += (_, _) => chosen = code;
            options.Children.Add(rb);
        }
        panel.Children.Add(options);
        var apply = new Button
        {
            Style = (Style)FindResource("PrimaryButton"), Content = L.T("Применить и перезапустить"),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 18, 0, 0),
        };
        apply.Click += (_, _) => Overlay.CompleteContent(true);
        panel.Children.Add(apply);

        if (!await Overlay.ShowContentAsync(L.T("Сменить тему"), L.T("Оформление интерфейса"), panel, 540, L.T("Отмена"), "")) return;
        if (chosen == UI.Theme.Current) { Overlay.Hide(); return; }

        _settings.Theme = chosen;
        AppLog.Info("settings.theme", L.F("Тема оформления изменена: {0}", chosen == UI.Theme.Light ? L.T("Светлая") : L.T("Тёмная")));
        _restarting = true;
        App.Restart(); // настройки сохраняются при закрытии окна
    }

    /// <summary>Миниатюра окна в цветах темы для окна выбора темы.</summary>
    private static Border ThemePreview(string window, string bar, string side, string text)
    {
        static SolidColorBrush B(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
        var grid = new Grid { Width = 150, Height = 90 };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var top = new Border { Background = B(bar), BorderBrush = B("#40808080"), BorderThickness = new Thickness(0, 0, 0, 1) };
        Grid.SetColumnSpan(top, 2);
        grid.Children.Add(top);
        var sidebar = new StackPanel { Background = B(side), Margin = new Thickness(0) };
        for (var i = 0; i < 4; i++) sidebar.Children.Add(new Border { Height = 4, Margin = new Thickness(6, 7, 8, 0), CornerRadius = new CornerRadius(2), Background = B(i == 0 ? "#4DA3FF" : "#60808080") });
        Grid.SetRow(sidebar, 1);
        grid.Children.Add(sidebar);
        var content = new StackPanel { Margin = new Thickness(10, 8, 10, 0) };
        content.Children.Add(new Border { Height = 6, Width = 60, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(3), Background = B(text) });
        for (var i = 0; i < 3; i++) content.Children.Add(new Border { Height = 4, Margin = new Thickness(0, 8, 0, 0), CornerRadius = new CornerRadius(2), Background = B("#70808080") });
        Grid.SetRow(content, 1);
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);
        return new Border { Background = B(window), CornerRadius = new CornerRadius(6), ClipToBounds = true, BorderBrush = B("#50808080"), BorderThickness = new Thickness(1), Child = grid };
    }

    private bool _restarting;

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshCurrentAsync();

    // ---------------- Окно ----------------

    private void RestoreWindowBounds()
    {
        Width = Math.Max(MinWidth, _settings.Width);
        Height = Math.Max(MinHeight, _settings.Height);
        if (_settings.Left is { } left && _settings.Top is { } top &&
            left >= SystemParameters.VirtualScreenLeft && top >= SystemParameters.VirtualScreenTop &&
            left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100 &&
            top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        if (_settings.Maximized) WindowState = WindowState.Maximized;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_restarting && Overlay.IsBusy && MessageBox.Show(this, L.T("Выполняется операция. Всё равно выйти?"), "FullUtilities",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }

        var bounds = WindowState == WindowState.Normal && !_fullScreen ? new Rect(Left, Top, Width, Height) : base.RestoreBounds;
        if (!bounds.IsEmpty)
        {
            _settings.Left = bounds.Left;
            _settings.Top = bounds.Top;
            _settings.Width = bounds.Width;
            _settings.Height = bounds.Height;
        }
        _settings.Maximized = _fullScreen ? _prevState == WindowState.Maximized : WindowState == WindowState.Maximized;
        _settings.Save();
        base.OnClosing(e);
    }

    /// <summary>Заголовок и рамка окна в цветах темы (DWM).</summary>
    private void ApplyTitleBarColors() => UI.Theme.ApplyWindowFrame(this);
}

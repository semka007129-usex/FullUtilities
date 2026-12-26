using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FullUtilities.Services;
using Microsoft.Win32;

namespace FullUtilities.Setup;

/// <summary>Мастер установки (и удаления) FullUtilities в стиле программы.</summary>
public sealed class SetupWindow : Window
{
    public enum SetupMode { Install, Uninstall }

    private readonly SetupMode _mode;
    private readonly ResourceDictionary _res = Application.Current.Resources;
    private readonly TextBlock _title = new() { FontSize = 20, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _step = new() { FontSize = 13.5 };
    private readonly ContentControl _content = new() { Focusable = false };
    private readonly Button _back = new();
    private readonly Button _next = new();
    private readonly Button _cancel = new();

    private int _page;
    private string _lang;
    private string _dir;
    private bool _desktop = true, _startMenu = true, _launch = true, _removeData, _accepted;
    private bool _busy;
    private string? _error;
    private Grid? _progressBar;
    private TextBlock? _progressText;

    public SetupWindow(SetupMode mode)
    {
        _mode = mode;
        var installed = Installer.Installed();
        _dir = installed?.Dir ?? Installer.DefaultDir;
        _lang = File.Exists(Path.Combine(AppSettings.DataDir, "settings.json"))
            ? AppSettings.Load().Language
            : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "ru" : "en";
        L.SetLanguage(_lang);

        Title = mode == SetupMode.Install ? "FullUtilities Setup" : "FullUtilities Uninstall";
        Width = Math.Min(710, SystemParameters.WorkArea.Width);
        Height = Math.Min(540, SystemParameters.WorkArea.Height);
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = (Brush)_res["B.Window"];
        Foreground = (Brush)_res["B.Text"];
        FontFamily = (FontFamily)_res["F.Text"];
        FontSize = 14.5;
        Icon = new BitmapImage(new Uri("pack://application:,,,/Assets/app.ico"));

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Шапка
        var header = new Border { Background = (Brush)_res["B.Sidebar"], BorderBrush = (Brush)_res["B.Border"], BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(24, 18, 24, 18) };
        var hp = new StackPanel { Orientation = Orientation.Horizontal };
        hp.Children.Add(new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/app.png")), Width = 44, Height = 44, Margin = new Thickness(0, 0, 14, 0) });
        var ht = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _title.Foreground = (Brush)_res["B.Text"];
        _step.Foreground = (Brush)_res["B.TextMuted"];
        ht.Children.Add(_title);
        ht.Children.Add(_step);
        hp.Children.Add(ht);
        header.Child = hp;
        root.Children.Add(header);

        _content.Margin = new Thickness(28, 22, 28, 10);
        Grid.SetRow(_content, 1);
        root.Children.Add(_content);

        // Кнопки
        var footer = new Border { BorderBrush = (Brush)_res["B.Border"], BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(24, 14, 24, 14) };
        var fp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        _back.Style = (Style)_res["GhostButton"];
        _next.Style = (Style)_res["PrimaryButton"];
        _cancel.Style = (Style)_res["GhostButton"];
        _next.Margin = new Thickness(10, 0, 0, 0);
        _cancel.Margin = new Thickness(10, 0, 0, 0);
        _back.Click += (_, _) => { _page--; Rebuild(); };
        _next.Click += async (_, _) => await NextAsync();
        _cancel.Click += (_, _) => Close();
        fp.Children.Add(_back);
        fp.Children.Add(_next);
        fp.Children.Add(_cancel);
        footer.Child = fp;
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        Content = root;
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
        SourceInitialized += (_, _) => UI.Theme.ApplyWindowFrame(this);
        Rebuild();
    }

    private int PageCount => _mode == SetupMode.Install ? 5 : 3;
    private bool IsProgressPage => _mode == SetupMode.Install ? _page == 3 : _page == 1;
    private bool IsLicensePage => _mode == SetupMode.Install && _page == 1;
    private bool IsLastPage => _page == PageCount - 1;

    // ---------------- Страницы ----------------

    private void Rebuild()
    {
        _title.Text = _mode == SetupMode.Install ? L.F("Установка FullUtilities {0}", Installer.Version) : L.T("Удаление FullUtilities");
        _step.Text = L.F("Шаг {0} из {1}", _page + 1, PageCount);
        _back.Content = L.T("Назад");
        _cancel.Content = L.T("Отмена");
        _back.Visibility = _page > 0 && !IsProgressPage && !IsLastPage ? Visibility.Visible : Visibility.Collapsed;
        _cancel.Visibility = IsProgressPage || IsLastPage ? Visibility.Collapsed : Visibility.Visible;
        _next.IsEnabled = !IsProgressPage && (!IsLicensePage || _accepted);

        _content.Content = _mode == SetupMode.Install
            ? _page switch { 0 => WelcomePage(), 1 => LicensePage(), 2 => OptionsPage(), 3 => ProgressPage(), _ => FinishPage() }
            : _page switch { 0 => UninstallConfirmPage(), 1 => ProgressPage(), _ => FinishPage() };

        if (!IsLicensePage && _content.Content is StackPanel page)
        {
            _content.Content = null;
            _content.Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }
        _next.Content = _mode == SetupMode.Install
            ? _page switch { 2 => L.T("Установить"), 4 => L.T("Готово"), _ => L.T("Далее") }
            : _page switch { 0 => L.T("Удалить"), 2 => L.T("Готово"), _ => L.T("Далее") };
        _next.Style = (Style)_res[_mode == SetupMode.Uninstall && _page == 0 ? "DangerButton" : "PrimaryButton"];
    }

    private UIElement WelcomePage()
    {
        var p = new StackPanel();
        p.Children.Add(Text(L.T("Добро пожаловать в мастер установки FullUtilities"), 16, FontWeights.SemiBold));
        p.Children.Add(Text(L.T("Диагностика оборудования, антивирус, управление приложениями и обслуживание Windows."), 13, dim: true, top: 10));

        var installed = Installer.Installed();
        if (installed is { } i)
            p.Children.Add(Text(L.F("Найдена установленная версия {0} — она будет обновлена. Настройки сохранятся.", i.Version), 13, top: 14, brush: "B.MatchBorder"));

        p.Children.Add(Text(L.T("Язык / Language"), 12, dim: true, top: 22));
        var langs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var (code, name) in new[] { ("ru", L.RussianName), ("en", "English") })
        {
            var rb = new RadioButton
            {
                Style = (Style)_res["Chip"], GroupName = "SetupLang", IsChecked = _lang == code,
                Content = new TextBlock { Text = name, Margin = new Thickness(8, 3, 8, 3), FontSize = 15, Tag = L.NoTranslate },
            };
            rb.Checked += (_, _) => { _lang = code; L.SetLanguage(code); Rebuild(); };
            langs.Children.Add(rb);
        }
        p.Children.Add(langs);
        p.Children.Add(Text(L.T("Для работы программе нужны права администратора. .NET устанавливать не нужно — всё необходимое уже внутри."), 12, dim: true, top: 22));
        return p;
    }

    /// <summary>Лицензионное соглашение: установка продолжается только после согласия.</summary>
    private UIElement LicensePage()
    {
        var p = new DockPanel();
        var title = Text(Core.LicenseText.Title, 15, FontWeights.SemiBold);
        DockPanel.SetDock(title, Dock.Top);
        p.Children.Add(title);

        var accept = Check(L.T("Я принимаю условия лицензионного соглашения"), _accepted, v => { _accepted = v; _next.IsEnabled = v; }, 10);
        DockPanel.SetDock(accept, Dock.Bottom);
        p.Children.Add(accept);

        var text = new StackPanel { Margin = new Thickness(12, 10, 16, 12) };
        text.Children.Add(Text(Core.LicenseText.Copyright, 12.5, brush: "B.Accent"));
        foreach (var s in Core.LicenseText.Sections)
        {
            text.Children.Add(Text(s.Title, 12.5, FontWeights.SemiBold, top: 10));
            foreach (var para in s.Paragraphs) text.Children.Add(Text(para, 12, dim: true, top: 3));
            if (s.Bullets is { } bullets)
                foreach (var b in bullets) text.Children.Add(Text("•  " + b, 12, dim: true, top: 3));
        }
        text.Children.Add(Text(Core.LicenseText.Acceptance, 12, top: 12));
        foreach (var t in text.Children.OfType<TextBlock>()) t.Tag = L.NoTranslate;
        p.Children.Add(new Border
        {
            Margin = new Thickness(0, 10, 0, 0), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
            BorderBrush = (Brush)_res["B.Border"], Background = (Brush)_res["B.Input"],
            Child = new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
        });
        return p;
    }

    private UIElement OptionsPage()
    {
        var p = new StackPanel();
        p.Children.Add(Text(L.T("Папка установки"), 14, FontWeights.SemiBold));
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var browse = new Button { Style = (Style)_res["GhostButton"], Content = L.T("Обзор…"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 6, 14, 6) };
        DockPanel.SetDock(browse, Dock.Right);
        var box = new TextBox
        {
            Text = _dir, Height = 32, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0),
            Background = (Brush)_res["B.Panel"], Foreground = (Brush)_res["B.Text"], BorderBrush = (Brush)_res["B.Border"],
            CaretBrush = (Brush)_res["B.Text"],
        };
        box.TextChanged += (_, _) => { _dir = box.Text.Trim(); UpdateSpace(); };
        browse.Click += (_, _) =>
        {
            var dlg = new OpenFolderDialog { Title = L.T("Выберите папку для установки") };
            if (dlg.ShowDialog(this) == true) box.Text = Path.Combine(dlg.FolderName, "FullUtilities");
        };
        row.Children.Add(browse);
        row.Children.Add(box);
        p.Children.Add(row);

        _space = Text("", 12, dim: true, top: 8);
        p.Children.Add(_space);
        UpdateSpace();

        p.Children.Add(Text(L.T("Ярлыки"), 14, FontWeights.SemiBold, top: 22));
        p.Children.Add(Check(L.T("Создать ярлык на рабочем столе"), _desktop, v => _desktop = v, 10));
        p.Children.Add(Check(L.T("Добавить в меню «Пуск»"), _startMenu, v => _startMenu = v, 8));
        if (_error is not null) p.Children.Add(Text(_error, 12.5, top: 16, brush: "B.Danger"));
        return p;
    }

    private TextBlock? _space;

    private void UpdateSpace()
    {
        if (_space is null) return;
        try
        {
            var need = new FileInfo(Environment.ProcessPath!).Length;
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(_dir))!);
            _space.Text = L.F("Требуется: {0} · свободно на диске {1} {2}", Format.Size(need), drive.Name.TrimEnd('\\'), Format.Size(drive.AvailableFreeSpace));
        }
        catch { _space.Text = L.T("Укажите корректный путь к папке"); }
    }

    private UIElement UninstallConfirmPage()
    {
        var p = new StackPanel();
        p.Children.Add(Text(L.T("Удалить FullUtilities с этого компьютера?"), 16, FontWeights.SemiBold));
        p.Children.Add(Text(L.T("Будут удалены программа, ярлыки и запись в списке приложений Windows, остановлена активная защита и её автозапуск."), 13, dim: true, top: 10));
        p.Children.Add(Check(L.T("Удалить также настройки, журналы и карантин"), _removeData, v => _removeData = v, 20));
        return p;
    }

    private UIElement ProgressPage()
    {
        var p = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        p.Children.Add(Text(_mode == SetupMode.Install ? L.T("Установка…") : L.T("Удаление…"), 16, FontWeights.SemiBold));
        _progressBar = new Grid { Height = 10, Margin = new Thickness(0, 18, 0, 0) };
        _progressBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) });
        _progressBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100, GridUnitType.Star) });
        var track = new Border { CornerRadius = new CornerRadius(5), Background = (Brush)_res["B.BarTrack"] };
        Grid.SetColumnSpan(track, 2);
        _progressBar.Children.Add(track);
        _progressBar.Children.Add(new Border { CornerRadius = new CornerRadius(5), Background = (Brush)_res["B.Accent"] });
        p.Children.Add(_progressBar);
        _progressText = Text(L.T("Подготовка…"), 12.5, dim: true, top: 10);
        p.Children.Add(_progressText);
        return p;
    }

    private void SetProgress(double percent, string text)
    {
        if (_progressBar is null || _progressText is null) return;
        percent = Math.Clamp(percent, 0, 100);
        _progressBar.ColumnDefinitions[0].Width = new GridLength(percent, GridUnitType.Star);
        _progressBar.ColumnDefinitions[1].Width = new GridLength(100 - percent, GridUnitType.Star);
        _progressText.Text = text;
    }

    private UIElement FinishPage()
    {
        var p = new StackPanel();
        var ok = _error is null;
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new TextBlock
        {
            Text = ok ? "" : "", FontFamily = (FontFamily)_res["F.Icons"], FontSize = 30,
            Foreground = (Brush)_res[ok ? "B.Success" : "B.Danger"], Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center,
        });
        head.Children.Add(Text(_mode == SetupMode.Install
            ? ok ? L.T("FullUtilities установлена") : L.T("Установка не завершена")
            : ok ? L.T("FullUtilities удалена") : L.T("Удаление не завершено"), 17, FontWeights.SemiBold));
        p.Children.Add(head);

        if (!ok) p.Children.Add(Text(_error!, 13, top: 14, brush: "B.Danger"));
        else if (_mode == SetupMode.Install)
        {
            p.Children.Add(Text(L.F("Программа установлена в папку {0}. Её можно запустить с рабочего стола или из меню «Пуск».", _dir), 13, dim: true, top: 14));
            p.Children.Add(Modules.Diagnostics.SensorSetup.Panel(this));
            p.Children.Add(Check(L.T("Запустить FullUtilities"), _launch, v => _launch = v, 12));
        }
        else p.Children.Add(Text(L.T("Оставшиеся файлы программы будут удалены через несколько секунд после закрытия этого окна."), 13, dim: true, top: 14));
        return p;
    }

    // ---------------- Действия ----------------

    private async Task NextAsync()
    {
        if (IsLastPage)
        {
            if (_mode == SetupMode.Install && _error is null && _launch)
            {
                try { Process.Start(new ProcessStartInfo(Path.Combine(_dir, Installer.ExeName)) { UseShellExecute = true, WorkingDirectory = _dir }); } catch { }
            }
            Close();
            return;
        }

        if (_mode == SetupMode.Install && _page == 2)
        {
            if (!ValidateDir()) { Rebuild(); return; }
            _page = 3;
            Rebuild();
            await RunAsync(() => Installer.InstallAsync(_dir, _desktop, _startMenu, _lang,
                new Progress<(double Percent, string Text)>(x => SetProgress(x.Percent, x.Text))));
            return;
        }

        if (_mode == SetupMode.Uninstall && _page == 0)
        {
            _page = 1;
            Rebuild();
            await RunAsync(async () =>
            {
                SetProgress(30, L.T("Остановка активной защиты и фоновых процессов…"));
                await Task.Delay(300);
                await Task.Run(() => Installer.Uninstall(_removeData));
                SetProgress(100, L.T("Готово"));
            });
            return;
        }

        _page++;
        Rebuild();
    }

    private async Task RunAsync(Func<Task> work)
    {
        _busy = true;
        _error = null;
        try { await work(); }
        catch (UnauthorizedAccessException) { _error = L.T("Нет доступа к папке. Запустите установщик от имени администратора или выберите другую папку."); }
        catch (IOException ex) { _error = L.F("Не удалось записать файлы: {0}", ex.Message); }
        catch (Exception ex) { _error = ex.Message; }
        _busy = false;
        await Task.Delay(400);
        _page = PageCount - 1;
        Rebuild();
    }

    private bool ValidateDir()
    {
        _error = null;
        try
        {
            var full = Path.GetFullPath(_dir);
            if (Path.GetPathRoot(full)!.TrimEnd('\\').Equals(full.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                _error = L.T("Нельзя устанавливать программу в корень диска — выберите папку.");
            else _dir = full;
        }
        catch { _error = L.T("Укажите корректный путь к папке"); }
        return _error is null;
    }

    // ---------------- Элементы ----------------

    private TextBlock Text(string text, double size, FontWeight? weight = null, bool dim = false, double top = 0, string? brush = null) => new()
    {
        Text = text,
        FontSize = size + 1.5,
        FontWeight = weight ?? FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap,
        Foreground = (Brush)_res[brush ?? (dim ? "B.TextDim" : "B.Text")],
        Margin = new Thickness(0, top, 0, 0),
        LineHeight = (size + 1.5) * 1.45,
    };

    private CheckBox Check(string text, bool value, Action<bool> set, double top)
    {
        var cb = new CheckBox { Content = new TextBlock { Text = text, Foreground = (Brush)_res["B.Text"] }, IsChecked = value, Margin = new Thickness(0, top, 0, 0) };
        cb.Checked += (_, _) => set(true);
        cb.Unchecked += (_, _) => set(false);
        return cb;
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FullUtilities.Core;
using FullUtilities.Modules.Antivirus.Dialogs;
using FullUtilities.Services;
using FullUtilities.Services.Security;

namespace FullUtilities.Modules.Antivirus.Pages;

/// <summary>Главная страница антивируса: состояние ПК, кнопка «ПРОВЕРИТЬ», разделы.</summary>
public partial class HomePage : UserControl, IRefreshableView
{
    private readonly IAppHost _host;
    private readonly AntivirusView _owner;
    private readonly SystemLoad _load = new();
    private readonly DispatcherTimer _loadTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _scanTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _scanWasRunning;
    private bool _refreshing;

    public HomePage(IAppHost host, AntivirusView owner)
    {
        _host = host;
        _owner = owner;
        InitializeComponent();

        _loadTimer.Tick += (_, _) => UpdateLoad();
        _scanTimer.Tick += (_, _) => UpdateScanBanner();
        Loaded += (_, _) => { _load.Sample(); _loadTimer.Start(); _scanTimer.Start(); UpdateScanBanner(); };
        Unloaded += (_, _) => { _loadTimer.Stop(); _scanTimer.Stop(); };
        ThreatCenter.Changed += () => Dispatcher.BeginInvoke(async () => { if (IsLoaded) await RefreshAsync(); });
    }

    public async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            _host.SetStatus(L.T("Получение состояния защиты…"));
            QuarantineValue.Text = Format.Plural(QuarantineService.Count, L.T("файл"), L.T("файла"), L.T("файлов"));
            var protection = ProtectionSettings.Load();
            ActiveProtectionValue.Text = protection.AnyFeature
                ? L.F("Включена · {0} из 5", protection.EnabledCount)
                : L.T("Выключена");
            ActiveProtectionValue.Foreground = Brush(protection.AnyFeature ? "B.Success" : "B.TextDim");
            LastScanValue.Text = ThreatCenter.Store.LastScan is { } d
                ? $"{d:dd.MM.yyyy HH:mm} ({ThreatCenter.ScanKindText(ThreatCenter.Store.LastScanKind)})" : L.T("ещё не выполнялась");

            var startup = await Task.Run(StartupService.Load);
            StartupValue.Text = L.F("{0} · включено: {1}", Format.Plural(startup.Count, L.T("программа"), L.T("программы"), L.T("программ")), startup.Count(s => s.Enabled));

            var statusTask = DefenderService.GetStatusAsync();
            var threatsTask = ThreatCenter.LoadAsync();
            var productsTask = AntivirusProducts.LoadAsync();
            await Task.WhenAll(statusTask, threatsTask, productsTask);
            Apply(statusTask.Result, threatsTask.Result, productsTask.Result);
            _host.SetStatus(L.T("Готово"));
        }
        catch (Exception ex) { _host.SetStatus(L.T("Не удалось получить состояние защиты: ") + ex.Message); }
        finally { _refreshing = false; }
    }

    private void Apply(DefenderStatus s, List<ThreatItem> threats, List<AntivirusProduct> others)
    {
        var active = threats.Where(t => t.IsActive).ToList();
        var level = ThreatCenter.Level(threats);
        var thirdParty = others.FirstOrDefault(o => o.Enabled);

        // Защита в реальном времени
        if (!s.Available)
        {
            DefenderValue.Text = L.T("Нет данных");
            DefenderValue.Foreground = Brush("B.MatchBorder");
        }
        else
        {
            DefenderValue.Text = s.RealTimeProtection ? L.T("Включена") : L.T("Выключена");
            DefenderValue.Foreground = Brush(s.RealTimeProtection ? "B.Success" : thirdParty is null ? "B.Danger" : "B.MatchBorder");
        }

        // Уровень угрозы
        ThreatValue.Text = active.Count == 0
            ? L.T("Нет угроз")
            : $"{ThreatItem.SeverityName(level)} · {Format.Plural(active.Count, L.T("угроза"), L.T("угрозы"), L.T("угроз"))}";
        ThreatValue.Foreground = Brush(ThreatItem.SeverityBrushKey(level));

        // Базы
        SignaturesValue.Text = s.SignaturesUpdated is { } sig
            ? L.F("обновлены {0:dd.MM.yyyy}", sig) + (s.SignatureVersion is null ? "" : $" · {s.SignatureVersion}")
            : L.T("нет данных");
        var outdated = s.SignaturesUpdated is { } u && DateTime.Now - u > TimeSpan.FromDays(7);
        SignaturesValue.Foreground = Brush(outdated ? "B.MatchBorder" : "B.TextDim");

        // Если Защитник был проверен раньше программы — показываем его дату
        if (ThreatCenter.Store.LastScan is null)
        {
            var defenderLast = new[] { s.LastQuickScan, s.LastFullScan }.Max();
            if (defenderLast is { } dl) LastScanValue.Text = L.F("{0:dd.MM.yyyy HH:mm} (Защитник Windows)", dl);
        }

        // Общий вывод
        string title, subtitle, color, mark;
        if (active.Count > 0 && level >= ThreatSeverity.Medium)
        {
            (title, color, mark) = (L.T("Обнаружены угрозы"), "B.Danger", "");
            subtitle = L.T("Откройте «Уровень угрозы», чтобы удалить угрозы или переместить их в карантин.");
        }
        else if (s.Available && !s.RealTimeProtection && thirdParty is null)
        {
            (title, color, mark) = (L.T("Компьютер под угрозой"), "B.Danger", "");
            subtitle = L.T("Защита в реальном времени выключена. Нажмите на строку ниже, чтобы включить её.");
        }
        else if (active.Count > 0)
        {
            (title, color, mark) = (L.T("Есть замечания"), "B.MatchBorder", "");
            subtitle = L.T("Найдены угрозы низкого уровня — рекомендуется их просмотреть.");
        }
        else
        {
            (title, color, mark) = (L.T("Компьютер защищён"), "B.Success", "");
            subtitle = s.RealTimeProtection || thirdParty is null
                ? L.T("Активных угроз не найдено. Защита работает.")
                : L.F("Активных угроз не найдено. Защиту в реальном времени обеспечивает {0}.", thirdParty.Name);
        }
        if (outdated) subtitle += L.T(" Антивирусные базы давно не обновлялись.");

        StatusTitle.Text = title;
        StatusTitle.Foreground = Brush(color);
        StatusSubtitle.Text = subtitle;
        ShieldGlyph.Foreground = Brush(color);
        ShieldHalo.Fill = Brush(color);
        ShieldMark.Text = mark;
        ShieldMark.Foreground = Brush(color);
        UpdateLoad();
    }

    private void UpdateLoad()
    {
        _load.Sample();
        LoadValue.Text = L.F("{0} · ЦП {1:0}% · ОЗУ {2:0}% ({3:0.0} из {4:0.0} ГБ)", _load.StateText, _load.CpuPercent, _load.RamPercent, _load.RamUsedGb, _load.RamTotalGb);
        LoadValue.Foreground = Brush(_load.State switch
        {
            LoadState.Good => "B.Success",
            LoadState.Medium => "B.MatchBorder",
            _ => "B.Danger",
        });
    }

    private Brush Brush(string key) => (Brush)FindResource(key);

    // ---------------- Действия ----------------

    private void Defender_Click(object sender, RoutedEventArgs e)
    {
        DefenderService.OpenProtectionSettings();
        _host.SetStatus(L.T("Открыты настройки «Защита от вирусов и угроз». После изменения нажмите F5 для обновления."));
    }

    private async void Threats_Click(object sender, RoutedEventArgs e)
    {
        if (_host.Overlay.IsBusy) return;
        await ThreatsPanel.ShowAsync(_host);
        await RefreshAsync();
    }

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_host.Overlay.IsBusy) return;
        await ScanFlow.RunAsync(_host);
        await RefreshAsync();
    }

    private void UpdateScanBanner()
    {
        var running = ScanJob.IsRunning(out var s);
        if (running && s is not null)
        {
            ScanBanner.Visibility = Visibility.Visible;
            ScanBannerTitle.Text = L.F("Идёт {0}", s.Title.ToLowerInvariant()) + (s.Total > 0 ? L.F(" · {0} из {1}", s.Done, s.Total) : "");
            ScanBannerText.Text = string.IsNullOrEmpty(s.Current) ? L.T("Подготовка…") : L.T("Проверяется: ") + s.Current;
        }
        else
        {
            ScanBanner.Visibility = Visibility.Collapsed;
            if (_scanWasRunning) _ = RefreshAsync(); // проверка завершилась — обновляем состояние
        }
        _scanWasRunning = running;
    }

    private async void ScanBanner_Click(object sender, RoutedEventArgs e)
    {
        if (_host.Overlay.IsBusy) return;
        await ScanFlow.AttachAsync(_host);
        await RefreshAsync();
    }

    private async void ActiveProtection_Click(object sender, RoutedEventArgs e)
    {
        if (_host.Overlay.IsBusy) return;
        await _host.Overlay.ShowContentAsync(L.T("Активная защита"), L.T("Защита компьютера в реальном времени, даже когда программа закрыта"),
            new ActiveProtectionPanel(_host), 720, L.T("Готово"), "", "B.Success");
        await RefreshAsync();
    }

    private void Startup_Click(object sender, RoutedEventArgs e) => _owner.Open(new StartupPage(_host));

    private void Quarantine_Click(object sender, RoutedEventArgs e) => _owner.Open(new QuarantinePage(_host));
    private void OtherAntivirus_Click(object sender, RoutedEventArgs e) => _owner.Open(new OtherAntivirusPage(_host));
    private void VirusInfo_Click(object sender, RoutedEventArgs e) => _owner.Open(new VirusInfoPage());
}

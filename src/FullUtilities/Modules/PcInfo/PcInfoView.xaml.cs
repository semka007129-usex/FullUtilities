using System.Windows;
using System.Windows.Controls;
using FullUtilities.Core;
using FullUtilities.Services.Hardware;

namespace FullUtilities.Modules.PcInfo;

/// <summary>Раздел «Сведения о ПК».</summary>
public partial class PcInfoView : UserControl, IRefreshableView
{
    private readonly IAppHost _host;
    private PcSummary? _summary;
    private List<InfoSection>? _sections;

    public PcInfoView(IAppHost host)
    {
        _host = host;
        InitializeComponent();
    }

    public async Task RefreshAsync()
    {
        Loading.Visibility = Visibility.Visible;
        _host.SetStatus(L.T("Сбор сведений о компьютере…"));
        try
        {
            var data = await PcInfoService.LoadAsync();
            if (data is null)
            {
                _host.SetStatus(L.T("Не удалось получить сведения о компьютере"));
                return;
            }
            (_summary, _sections) = data.Value;
            SumName.Text = _summary.ComputerName;
            SumOs.Text = _summary.Os;
            SumCpu.Text = _summary.Cpu;
            SumBoard.Text = _summary.Board;
            SumRam.Text = _summary.Ram;
            SumGpu.Text = _summary.Gpu;
            SumStorage.Text = _summary.Storage;
            Sections.ItemsSource = _sections;
            _host.SetStatus(L.T("Готово"));
        }
        catch (Exception ex) { _host.SetStatus(L.T("Ошибка: ") + ex.Message); }
        finally { Loading.Visibility = Visibility.Collapsed; }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_summary is null || _sections is null) return;
        try
        {
            Clipboard.SetText(PcInfoService.ToText(_summary, _sections));
            _host.SetStatus(L.T("Отчёт о компьютере скопирован в буфер обмена"));
        }
        catch { }
    }
}

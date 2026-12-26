using System.IO;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FullUtilities.Core;
using FullUtilities.Services;

namespace FullUtilities.Modules.Memory;

/// <summary>Строка диска.</summary>
public sealed class DriveRow
{
    public required string Root { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public ImageSource? Icon { get; init; }
    public long Total { get; init; }
    public long Free { get; init; }
    public long Used => Total - Free;
    public double UsedRatio => Total > 0 ? (double)Used / Total : 0;
    public double BarWidth => 244 * UsedRatio;
    public string BarBrushKey => UsedRatio >= 0.9 ? "B.Danger" : UsedRatio >= 0.75 ? "B.MatchBorder" : "B.Accent";
    public string FreeText => L.F("Свободно {0} · занято {1:P0}", Format.Size(Free), UsedRatio);
    public string SizeText => L.F("{0} из {1}", Format.Size(Used), Format.Size(Total));
}

/// <summary>Список дисков компьютера.</summary>
public partial class DrivesPage : UserControl, IRefreshableView
{
    private readonly IAppHost _host;
    private readonly MemoryView _owner;

    public DrivesPage(IAppHost host, MemoryView owner)
    {
        _host = host;
        _owner = owner;
        InitializeComponent();
    }

    public async Task RefreshAsync()
    {
        _host.SetStatus(L.T("Поиск дисков…"));
        var rows = await Task.Run(LoadDrives);
        List.ItemsSource = rows;
        CountText.Text = L.T("Найдено дисков: ") + rows.Count;
        _host.SetStatus(L.T("Готово"));
    }

    private static List<DriveRow> LoadDrives()
    {
        var rows = new List<DriveRow>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady) continue;
                var type = d.DriveType switch
                {
                    DriveType.Fixed => L.T("Локальный диск"),
                    DriveType.Removable => L.T("Съёмный носитель (флешка)"),
                    DriveType.Network => L.T("Сетевой диск"),
                    DriveType.CDRom => L.T("Оптический диск"),
                    DriveType.Ram => L.T("RAM-диск"),
                    _ => L.T("Диск"),
                };
                var letter = d.Name.TrimEnd('\\');
                var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? type : d.VolumeLabel;
                rows.Add(new DriveRow
                {
                    Root = d.RootDirectory.FullName,
                    Title = $"{label} ({letter})",
                    Subtitle = $"{type} · {d.DriveFormat}",
                    Icon = IconExtractor.ForShellPath(d.RootDirectory.FullName),
                    Total = d.TotalSize,
                    Free = d.TotalFreeSpace,
                });
            }
            catch { /* диск отключили во время опроса */ }
        }
        return rows;
    }

    private void List_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is System.Windows.DependencyObject d &&
            ItemsControl.ContainerFromElement(List, d) is ListBoxItem { DataContext: DriveRow row })
            _owner.OpenDrive(row);
    }
}

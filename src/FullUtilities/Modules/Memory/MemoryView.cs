using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using FullUtilities.Core;

namespace FullUtilities.Modules.Memory;

/// <summary>Раздел «Использование памяти»: список дисков → анализ выбранного диска.</summary>
public sealed class MemoryView : ContentControl, IRefreshableView
{
    private readonly IAppHost _host;
    private readonly DrivesPage _drives;

    public MemoryView(IAppHost host)
    {
        _host = host;
        Focusable = false;
        _drives = new DrivesPage(host, this);
        Show(_drives);
    }

    public async void OpenDrive(DriveRow drive)
    {
        var page = new DiskPage(_host, this, drive);
        Show(page);
        await page.RefreshAsync();
    }

    public async void ShowDrives()
    {
        if (Content is DiskPage disk) disk.Cancel();
        Show(_drives);
        await _drives.RefreshAsync();
    }

    private void Show(FrameworkElement page)
    {
        page.Opacity = 0;
        Content = page;
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
    }

    public Task RefreshAsync() => Content is IRefreshableView r ? r.RefreshAsync() : Task.CompletedTask;
}

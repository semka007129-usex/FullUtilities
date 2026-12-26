using System.Windows;
using System.Windows.Controls;
using FullUtilities.Services.Security;
using FullUtilities.UI.Controls;
using Microsoft.Win32;

namespace FullUtilities.Modules.Antivirus.Dialogs;

/// <summary>Выбор типа проверки: быстрая, полная или выборочная.</summary>
public partial class ScanDialog : UserControl
{
    private readonly OperationOverlay _overlay;

    public ScanKind Kind { get; private set; }
    public string? Path { get; private set; }

    public ScanDialog(OperationOverlay overlay)
    {
        _overlay = overlay;
        InitializeComponent();
    }

    private void Choose(ScanKind kind)
    {
        Kind = kind;
        _overlay.CompleteContent(true);
    }

    private void Quick_Click(object sender, RoutedEventArgs e) => Choose(ScanKind.Quick);
    private void Full_Click(object sender, RoutedEventArgs e) => Choose(ScanKind.Full);
    private void StartCustom_Click(object sender, RoutedEventArgs e) => Choose(ScanKind.Custom);

    private void PickFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = L.T("Выберите файл или архив для проверки"),
            Filter = L.T("Все файлы (*.*)|*.*|Архивы|*.zip;*.rar;*.7z;*.tar;*.gz;*.cab;*.iso|Программы|*.exe;*.msi;*.dll;*.bat;*.cmd;*.ps1;*.js;*.vbs"),
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true) SetPath(dlg.FileName);
    }

    private void PickFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = L.T("Выберите папку для проверки") };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true) SetPath(dlg.FolderName);
    }

    private void SetPath(string path)
    {
        Path = path;
        SelectedPath.Text = path;
        SelectedPath.Foreground = (System.Windows.Media.Brush)FindResource("B.Text");
        StartCustom.IsEnabled = true;
    }
}

using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using FullUtilities.Services;

namespace FullUtilities.Modules.Diagnostics;

internal static class SensorSetup
{
    private const string Url = "https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe";
    // Official namazso.eu Authenticode-signed build, verified when pinning.
    private const string Digest = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";
    internal static bool Verified(Stream file) => file.Length == 3410960 && Convert.ToHexString(SHA256.HashData(file)) == Digest;

    internal static StackPanel Panel(Window owner)
    {
        var panel = new StackPanel { Margin = new Thickness(0,8,0,4) };
        var status = DiagnosticsView.Text(HardwareSensors.Installed
            ? L.T("PawnIO обнаружен. Доступность датчиков зависит от оборудования и прав.")
            : L.T("Для прямого доступа к датчикам процессора нужен драйвер PawnIO. Установка по желанию."),"B.TextDim",12);
        panel.Children.Add(status);
        if (HardwareSensors.Installed) return panel;
        var install = new Button { Content = L.T("Установить PawnIO"), Style = (Style)Application.Current.FindResource("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,6,0,0) };
        panel.Children.Add(install);
        install.Click += async (_,_) =>
        {
            if (HardwareSensors.Installed || MessageBox.Show(owner,
                L.T("Скачать официальный мастер PawnIO 2.2.0 с GitHub и открыть его? Драйвер предоставляет приложениям доступ к оборудованию. Выберите подписанную версию и оставьте доступ только администраторам. Может потребоваться перезагрузка."),
                "FullUtilities · PawnIO",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
            install.IsEnabled = false;
            status.Text = L.T("Получаем и проверяем установщик PawnIO…");
            try
            {
                var dir = Directory.CreateDirectory(Path.Combine(AppSettings.DataDir,"PawnIO","2.2.0")).FullName;
                var path = Path.Combine(dir,"PawnIO_setup.exe");
                if (!File.Exists(path))
                {
                    var offline = Path.Combine(AppContext.BaseDirectory,"PawnIO_setup.exe");
                    byte[] data;
                    if (File.Exists(offline))
                    {
                        using var input = File.OpenRead(offline);
                        if (!Verified(input)) throw new InvalidDataException();
                        input.Position = 0;
                        data = new byte[3410960];
                        await input.ReadExactlyAsync(data);
                    }
                    else
                    {
                        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(45), MaxResponseContentBufferSize = 3410960 };
                        data = await client.GetByteArrayAsync(Url);
                    }
                    if (!Verified(new MemoryStream(data,false))) throw new InvalidDataException();
                    if (!owner.IsVisible || !install.IsLoaded) return;
                    using var output = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    await output.WriteAsync(data);
                }
                using var locked = File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                if (!Verified(locked)) throw new InvalidDataException();
                if (!owner.IsVisible || !install.IsLoaded || HardwareSensors.Installed) return;
                using var process = Process.Start(new ProcessStartInfo(path)
                    { UseShellExecute=true, Verb="runas", WorkingDirectory=Environment.SystemDirectory });
                if (process==null) throw new IOException();
                status.Text = L.T("Завершите установку в окне PawnIO.");
                await process.WaitForExitAsync();
                await Task.Run(HardwareSensors.Close);
                status.Text = HardwareSensors.Installed ? L.T("PawnIO обнаружен. Если показания не появились, перезапустите Windows.")
                    : L.T("Установка PawnIO не завершена.");
            }
            catch (InvalidDataException) { status.Text = L.T("Файл PawnIO не прошёл проверку. Запуск отменён."); }
            catch (Exception) { status.Text = L.T("Мастер PawnIO недоступен. Проверьте подключение и права или установите подписанную версию с pawnio.eu."); }
            finally
            {
                install.Visibility = HardwareSensors.Installed ? Visibility.Collapsed : Visibility.Visible;
                install.IsEnabled=true;
            }
        };
        return panel;
    }
}

using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FullUtilities.Services;

/// <summary>Извлечение иконок программ (результат заморожен и может использоваться из любого потока).</summary>
public static class IconExtractor
{
    private static readonly Lazy<ImageSource?> DefaultIcon = new(() =>
        Extract(Path.Combine(Environment.SystemDirectory, "imageres.dll"), 11)
        ?? Extract(Path.Combine(Environment.SystemDirectory, "shell32.dll"), 2));

    public static ImageSource? Default => DefaultIcon.Value;

    /// <summary>Разбирает значение вида «"C:\app.exe",0».</summary>
    public static (string File, int Index) ParseIconPath(string value)
    {
        var v = Environment.ExpandEnvironmentVariables(value.Trim());
        var index = 0;
        var comma = v.LastIndexOf(',');
        if (comma > 0 && int.TryParse(v[(comma + 1)..].Trim(), out var i))
        {
            index = i;
            v = v[..comma];
        }
        return (v.Trim().Trim('"'), index);
    }

    public static ImageSource? ForEntry(UninstallEntry e)
    {
        if (!string.IsNullOrWhiteSpace(e.DisplayIcon))
        {
            var (file, index) = ParseIconPath(e.DisplayIcon);
            if (Extract(file, index) is { } icon) return icon;
        }

        // Продукты MSI хранят иконку в C:\Windows\Installer\{GUID}\
        if (Guid.TryParse(e.KeyName, out _))
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Installer", e.KeyName);
            try
            {
                if (Directory.Exists(dir))
                    foreach (var f in Directory.EnumerateFiles(dir).Where(f => f.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                        if (Extract(f, 0) is { } icon) return icon;
            }
            catch { }
        }

        // Первый .exe в папке установки
        if (e.ResolveInstallDir() is { } install)
        {
            try
            {
                var exe = Directory.EnumerateFiles(install, "*.exe")
                    .FirstOrDefault(f => !Path.GetFileName(f).StartsWith("unins", StringComparison.OrdinalIgnoreCase));
                if (exe is not null && Extract(exe, 0) is { } icon) return icon;
            }
            catch { }
        }
        return Default;
    }

    /// <summary>Системная иконка файла, папки или диска (как в Проводнике).</summary>
    public static ImageSource? ForShellPath(string path)
    {
        var info = new SHFILEINFO();
        var r = SHGetFileInfo(path, 0, ref info, (uint)System.Runtime.InteropServices.Marshal.SizeOf<SHFILEINFO>(), 0x100 /* SHGFI_ICON | LARGE */);
        if (r == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch { return null; }
        finally { Native.DestroyIcon(info.hIcon); }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attrs, ref SHFILEINFO info, uint size, uint flags);

    public static ImageSource? Extract(string file, int index)
    {
        if (string.IsNullOrWhiteSpace(file) || !File.Exists(file)) return null;
        try
        {
            if (file.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
            {
                var decoder = BitmapDecoder.Create(new Uri(file), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                var frame = decoder.Frames.OrderBy(f => Math.Abs(f.PixelWidth - 32)).First();
                frame.Freeze();
                return frame;
            }

            var large = new IntPtr[1];
            if (Native.ExtractIconEx(file, index, large, null, 1) == 0 || large[0] == IntPtr.Zero) return null;
            try
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(large[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally { Native.DestroyIcon(large[0]); }
        }
        catch { return null; }
    }
}

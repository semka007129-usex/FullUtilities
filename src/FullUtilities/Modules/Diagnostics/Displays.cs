using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;
using FullUtilities.UI;

namespace FullUtilities.Modules.Diagnostics;

internal static class Displays
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Display
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Monitor
    {
        public int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
    }

    private delegate bool Visit(nint handle, nint dc, nint rect, nint data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, Visit visit, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint handle, ref Monitor info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string name, int index, ref Display display, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    private sealed record Target(string Name, string Id, bool? Valid)
    {
        internal List<DisplayPattern.Mark> Marks { get; } = [];
    }

    internal static IReadOnlyList<DisplayPattern.Mark> Marks(Device device) =>
        device.Handle is Target target ? target.Marks : [];

    internal static string DescribeMarks(Device device) => string.Join("\n", Marks(device).Select((m, n) =>
        $"#{n+1}   {DisplayPattern.Title(m.Test)}   ·   X {m.X}   Y {m.Y}   ·   {m.Width} × {m.Height} px"));

    internal static void ClearMarks(Device device)
    {
        if (device.Handle is Target target) target.Marks.Clear();
    }

    internal static (string Id, string Name, bool? Valid) Parse(byte[]? data)
    {
        if (data is not { Length: >= 128 }) return ("—", "—", null);
        if (!data.AsSpan(0,8).SequenceEqual(new byte[] {0,255,255,255,255,255,255,0}) ||
            data.Take(128).Sum(b => b) % 256 != 0) return ("—", "—", false);
        var maker = data[8] * 256 + data[9];
        string id = new(new[] {10,5,0}.Select(n => (char)(64 + ((maker >> n) & 31))).ToArray());
        var name = "—";
        for (int i = 54; i <= 108; i += 18)
            if (data[i] == 0 && data[i+1] == 0 && data[i+3] == 0xfc)
                name = Encoding.ASCII.GetString(data, i+5, 13).Trim('\0',' ','\r','\n');
        return (id + BitConverter.ToUInt16(data, 10).ToString("X4"), name, true);
    }

    private static List<(Monitor Screen, Display Display)> Active()
    {
        var list = new List<(Monitor, Display)>();
        EnumDisplayMonitors(0, 0, (handle, _, _, _) =>
        {
            Monitor m = new() { Size = Marshal.SizeOf<Monitor>() };
            if (!GetMonitorInfo(handle, ref m)) return true;
            var count = list.Count;
            Display d = new() { Size = Marshal.SizeOf<Display>() };
            // EDD_GET_DEVICE_INTERFACE_NAME связывает интерфейс с конкретным экземпляром DISPLAY.
            for (int i = 0; EnumDisplayDevices(m.Name, i, ref d, 1); i++)
                if ((d.Flags & 1) != 0) list.Add((m,d));
            if (list.Count == count) list.Add((m,default));
            return true;
        }, 0);
        return list;
    }

    internal static Device[] Discover() => Active().Select(pair =>
    {
        var (m,d) = pair;
        var path = d.Id?.Split('#');
        byte[]? raw = null;
        if (path is { Length: >= 3 } && path[0].EndsWith("DISPLAY", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(
                    $@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{path[1]}\{path[2]}\Device Parameters");
                raw = key?.GetValue("EDID") as byte[];
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        var (id, name, valid) = Parse(raw);
        string pnp = path is { Length: >= 3 } ? path[1] : "—";
        bool different = valid == true && pnp != "—" && !id.Equals(pnp, StringComparison.OrdinalIgnoreCase);
        string relation = different ? L.T("Коды различаются. Возможна замена EDID драйвером.")
            : valid == true ? L.T("Коды совпали, но Windows может брать идентификатор из того же EDID.")
            : L.T("Нет достоверного EDID для сверки.");
        return new Device(Kind.Monitor, $"{m.Name}   ·   {(name == "—" ? d.Description ?? pnp : name)}",
            $"{m.Right - m.Left} × {m.Bottom - m.Top} px   ·   {d.Description}\nEDID   ·   {name}",
            different ? Verdict.Mismatch : Verdict.Unknown, $"Windows PnP {pnp}   /   EDID {id}\n{relation}",
            new Target(m.Name, d.Id ?? "", valid));
    }).ToArray();

    private static Monitor? Current(Device device)
    {
        if (device.Handle is Target t)
            foreach (var (m,d) in Active())
                if (m.Name == t.Name && (d.Id ?? "") == t.Id) return m;
        return null;
    }

    internal static Outcome Check(Device device)
    {
        if (device.Handle is not Target old ||
            Discover().Select(d => d.Handle).OfType<Target>().FirstOrDefault(t => t.Name == old.Name && t.Id == old.Id) is not { } current)
            return new(L.T("Дисплей недоступен."), null);
        return current.Valid switch
        {
            true => new(L.T("Контрольная сумма базового блока EDID верна. Пиксели не проверялись."), true),
            false => new(L.T("Некорректный заголовок или контрольная сумма EDID."), false),
            null => new(L.T("Дисплей подключён. EDID недоступен."), null)
        };
    }

    internal static Outcome Show(Window owner, Device device, ScreenTest start)
    {
        var unavailable = new Outcome(L.T("Дисплей недоступен."), null);
        if (Current(device) is not { } m || device.Handle is not Target target) return unavailable;
        var test = new DisplayPattern(start, target.Marks);
        var help = new TextBlock
        {
            Foreground = Theme.Brush("B.Text"), FontFamily = (System.Windows.Media.FontFamily)Application.Current.FindResource("F.Text"),
            FontSize = 16, TextWrapping = TextWrapping.Wrap, Tag = L.NoTranslate
        };
        var hints = new Border
        {
            Background = Theme.Brush("B.Panel"), BorderBrush = Theme.Brush("B.BorderStrong"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(18), Margin = new Thickness(18),
            MaxWidth = 640, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center,
            Child = help, Visibility = Visibility.Collapsed, IsHitTestVisible = false
        };
        var w = new Window
        {
            Owner = owner, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, Cursor = Cursors.None, Topmost = true,
            Background = Theme.Brush("B.PixelBlack"), WindowStartupLocation = WindowStartupLocation.Manual,
            Content = new Grid { Children = { test, hints } }
        };
        var patterns = Enum.GetValues<ScreenTest>();
        bool placed = false;
        void Describe() => help.Text = $"{(int)test.Test + 1} / {patterns.Length}    {DisplayPattern.Title(test.Test)}\n" +
            DisplayPattern.Hint(test.Test) + "\n\n" + DisplayPattern.Keys;
        void Step(int n)
        {
            test.Test = patterns[((int)test.Test + n + patterns.Length) % patterns.Length];
            test.InvalidateVisual();
            Describe();
        }
        Describe();
        w.SourceInitialized += (_, _) => placed = SetWindowPos(new WindowInteropHelper(w).Handle, -1,
            m.Left, m.Top, m.Right - m.Left, m.Bottom - m.Top, 0);
        w.Loaded += (_, _) => { if (!placed) w.Close(); };
        w.PreviewKeyDown += (_, e) =>
        {
            if (e.IsRepeat) return;
            if (e.Key == Key.Escape) w.Close();
            else if (e.Key is Key.Right or Key.Space) Step(1);
            else if (e.Key == Key.Left) Step(-1);
            else if (e.Key == Key.F1) hints.Visibility = hints.IsVisible ? Visibility.Collapsed : Visibility.Visible;
            else if (e.Key is Key.LeftShift or Key.RightShift) w.Cursor = Cursors.Cross;
            else if (e.Key == Key.G) { test.ShowGrid = !test.ShowGrid; test.InvalidateVisual(); }
            else if (e.Key == Key.M) { test.ShowMarks = !test.ShowMarks; test.InvalidateVisual(); }
            else if (e.Key == Key.Back && target.Marks.Count > 0)
            {
                target.Marks.RemoveAt(target.Marks.Count - 1);
                test.InvalidateVisual();
            }
        };
        w.PreviewKeyUp += (_, e) => { if (e.Key is Key.LeftShift or Key.RightShift) w.Cursor = Cursors.None; };
        w.MouseLeftButtonDown += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0) { Step(1); return; }
            if (target.Marks.Count >= 100 || test.ActualWidth <= 0 || test.ActualHeight <= 0) return;
            var p = e.GetPosition(test);
            var width = m.Right - m.Left;
            var height = m.Bottom - m.Top;
            target.Marks.Add(new(test.Test, Math.Clamp((int)(width * p.X / test.ActualWidth), 0, width-1),
                Math.Clamp((int)(height * p.Y / test.ActualHeight), 0, height-1), width, height));
            test.ShowMarks = true;
            test.InvalidateVisual();
        };
        w.MouseRightButtonDown += (_, _) => w.Close();
        w.ShowDialog();
        return placed ? new(L.T("Ручной просмотр завершён. Оценку пикселей выполняет пользователь."), null) : unavailable;
    }
}

using System.IO;
using System.Windows.Documents;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FullUtilities.Core;
using FullUtilities.UI;
using FullUtilities.UI.Controls;
using FullUtilities.Setup;

namespace FullUtilities.Modules.Diagnostics;

internal static class Program
{
    static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["verify-driver",var path])
        {
            using var input = File.OpenRead(path);
            Check(SensorSetup.Verified(input),"official PawnIO identity");
            Console.WriteLine("PawnIO package matches the pinned installer.");
            return;
        }
        Check(!SensorSetup.Verified(new MemoryStream(new byte[3410960])),"reject altered installer");
        Check(!SensorSetup.Verified(new MemoryStream()),"reject truncated installer");
        Check(HardwareSensors.Temperature([("MB · socket","°C",61),("CPU · clock","MHz",3000)])==null,"no board temperature as CPU");
        Check(HardwareSensors.Temperature([("CPU · Tctl","°C",55),("CPU · core","°C",65),("MB · temp","°C",78)])==65,"hottest CPU only");
        if (args is ["inventory"])
        {
            // Opt-in passive inventory only. Never invoke disk reads, stress, protection or repair.
            var groups = new[] { Storage.Discover(), Compute.Discover(), Ram.Discover().GetAwaiter().GetResult(), Displays.Discover() };
            foreach (var group in groups.SelectMany(items => items).GroupBy(d => d.Kind))
            {
                Check(group.All(d => !string.IsNullOrWhiteSpace(d.Name) && !string.IsNullOrWhiteSpace(d.Readings)), "device report");
                Console.WriteLine($"{group.Key} — {group.Count()}");
                foreach (var device in group)
                {
                    Console.WriteLine($"Specs {device.Specs.Length}, board {device.Board.Length}");
                    if (device.Kind is Kind.Cpu or Kind.Gpu)
                    {
                        _ = Compute.Measure(device);
                        Thread.Sleep(650);
                        var sample = Compute.Measure(device);
                        Console.WriteLine($"load {sample.Load.HasValue}, MHz {sample.MHz.HasValue}, temperature {sample.Celsius.HasValue}, threads {sample.Threads.Count(v=>v.HasValue)}, extra {sample.Extra.Count(e=>e.Value.HasValue)}");
                    }
                }
            }
            return;
        }
        if (args.Length == 3 && args[0] == "installer")
        {
            InstallerChecks.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]),
                Path.GetFullPath(".omc/install-" + Guid.NewGuid().ToString("N"))).GetAwaiter().GetResult();
            Console.WriteLine("Isolated clean install & 2.2.0 upgrade passed.");
            return;
        }
        var light = args.Contains("light");
        L.SetLanguage(light ? "en" : "ru");
        if (!light)
        {
            StorageChecks.Run().GetAwaiter().GetResult();
            MemoryDisplayChecks.Run();
            ComputeChecks.Run().GetAwaiter().GetResult();
            More().GetAwaiter().GetResult();
            Console.WriteLine("Disk, CPU/GPU, EDID, buffer limits, queue & cancellation passed.");
        }
        var app = new App();
        app.InitializeComponent();
        Theme.Apply(light ? "light" : "dark");
        L.RegisterXamlTranslation();
        var face = (FontFamily)app.FindResource("F.Text");
        foreach (var weight in new[] {FontWeights.Normal, FontWeights.Medium, FontWeights.SemiBold})
        {
            var typeface = new Typeface(face, FontStyles.Normal, weight, FontStretches.Normal);
            Check(typeface.TryGetGlyphTypeface(out var font) && font.FamilyNames.Values.Contains("Golos Text") &&
                font.Weight == weight && "Диагностика Hardware".All(c=>font.CharacterToGlyphMap.ContainsKey(c)), "Golos Text " + weight);
        }
        Check(ModuleRegistry.All.Select(m => m.Id).Distinct().Count() == 8, "module registry");
        Check(Changelog.Entries[0].Version == "3.0.0", "version");
        var host = new MainWindow();
        Check(host.FileMenuButton.IsEnabled && host.ManageMenuButton.IsEnabled && host.Title=="FullUtilities", "release menus");
        var consoles = host.ToolsPanel.Children.OfType<Button>().ToArray();
        Check(consoles.Length == 2 && consoles.All(x => x.IsEnabled), "consoles");
        var output = Directory.CreateDirectory(".omc/screens").FullName;
        var prefix = Path.Combine(output,light ? "light-en-" : "dark-ru-");
        var buttons = host.NavPanel.Children.OfType<RadioButton>().Concat(host.ToolsPanel.Children.OfType<RadioButton>()).ToArray();
        Check(buttons.Length == 8 && buttons.All(b => b.IsEnabled), "navigation enabled");
        foreach (var module in ModuleRegistry.All)
        {
            var screen = module.CreateView(host);
            Check(screen.GetType().Name.EndsWith("View") && screen.IsEnabled, module.Id);
            if (screen is Antivirus.AntivirusView av && av.PageHost.Content is FrameworkElement home)
            {
                home.BeginAnimation(UIElement.OpacityProperty, null);
                home.Opacity = 1;
            }
            Render(screen, prefix + module.Id);
            if (module.Id is "antivirus" or "repair")
            {
                Check(Descendants(screen).OfType<Button>().Count(b => b.IsEnabled) >= 3, module.Id + " actions");
                Render(screen, prefix + module.Id + "-minimum", 502, 416);
            }
        }
        var view = new DiagnosticsView(host);
        Check(ModuleRegistry.All[1].Id == "antivirus" && ModuleRegistry.All[2].Id == "diagnostics", "navigation order");
        buttons.Single(b => b.Content is StackPanel p && p.Children.OfType<TextBlock>().First().Text == L.T("Ремонт ПК")).IsChecked = true;
        Check(host.ContentHost.Content is Repair.RepairView, "repair navigation");
        var page = (FrameworkElement)host.ContentHost.Content;
        page.BeginAnimation(UIElement.OpacityProperty, null);
        page.Opacity = 1;
        host.Sidebar.Width = 284;
        var windowContent = (FrameworkElement)host.Content;
        host.Content = null;
        Render(windowContent, prefix + "main", 1164, 701);
        var wizard = new SetupWindow(SetupWindow.SetupMode.Install);
        var welcome = (FrameworkElement)wizard.Content;
        wizard.Content = null;
        welcome.Measure(new Size(694,501));
        welcome.Arrange(new Rect(0,0,694,501));
        var lang = Descendants(welcome).OfType<RadioButton>().First(b=>b.Content is TextBlock t &&
                        t.Text == (light ? "English" : L.RussianName));
        lang.IsChecked = true;
        Check(light==L.IsEnglish,"wizard language");
        Render(welcome,prefix+"setup",694,501);
        Render(new AboutProgramPanel(host, 630), prefix + "about");
        view.SetLoading(true);
        Render(view, prefix + "loading");
        Check(Descendants(view).OfType<Spinner>().Count()==1 && view.Children.Cast<UIElement>().Count(c=>c.Visibility==Visibility.Visible)==1,
            "single loading spinner");
        view.SetLoading(false);
        Render(view, prefix + "empty");
        Check(!Descendants(view).OfType<Spinner>().Any(),"spinner detached");
        Check(Descendants(view).OfType<Button>().Single(b => Equals(b.Content,L.T("Проверить всё"))).IsEnabled == false,
            "check all without devices");
        view.LoadReports(Enum.GetValues<Kind>().Select(kind => kind switch
        {
            Kind.Memory => MemoryDisplayChecks.Fixture,
            Kind.Disk => StorageChecks.Fixture with { Handle = ((Storage.Disk)StorageChecks.Fixture.Handle!) with { Offline=false } },
            _ => new Device(kind, "TEST " + kind, "TEST", Verdict.Unknown, "—")
                { Specs = [("ID","TEST"),("PCI","10DE")], Board = kind==Kind.Cpu ? [("BIOS","TEST BIOS")] : [] }
        }));
        foreach (var r in view.Reports.Where(x=>x.Device.Kind is Kind.Cpu or Kind.Gpu or Kind.Memory))
            for (int i=0;i<125;i++)
                r.Record(new Sample(30+Math.Sin(i*0.3)*15,2900+i*4,i%8==0?null:42+i%5)
                {
                    Time=DateTime.Now.AddSeconds(i-125),
                    Threads=Enumerable.Range(0,16).Select(x=>(double?)((i+7*x)%100)).ToArray(),
                    Extra=[("TEST RX","W",i%7==0?null:i)]
                });
        view.Select(0);
        var buffer = view.Reports.First(x=>x.Device.Kind==Kind.Cpu).History;
        var csv = DiagnosticsView.BuildCsv(buffer.ToArray());
        Check(buffer.Count==120 && csv.Split(Environment.NewLine,StringSplitOptions.RemoveEmptyEntries).Length==121 &&
            csv.Contains("TEST RX") && csv.Contains("CPU #15") && DiagnosticsView.BuildReport(view.Reports).Contains("TEST RX"),"sensor export");
        var metric = new Metric("TEST","%",[null,1,null,3,null]);
        Check(metric.Min==1 && metric.Max==3 && metric.Mean==2 && metric.Latest==null,"missing samples");
        Render(view, prefix + "overview");
        Check(Descendants(view).OfType<Button>().Single(b => Equals(b.Content,L.T("Проверить всё"))).IsEnabled,
            "check all with devices");
        Render(view, prefix + "minimum", 502, 416);
        var tabs = ((StackPanel)view.Children[0]).Children.OfType<WrapPanel>().Single().Children.OfType<RadioButton>().ToList();
        Check(tabs.Count == 7, "tabs");
        for (int i = 1; i < tabs.Count; i++)
        {
            tabs[i].IsChecked = true;
            Render(view, prefix + i);
            Render(view, prefix + "minimum-" + i, 502, 416);
            var actions = Descendants(view).OfType<Button>().Where(b => b.Content is string).ToArray();
            Check(actions.Length > 0 && actions.All(b => b.IsEnabled), "actions enabled on " + i);
            if (i==1)
            {
                var subtabs = Descendants(view).OfType<RadioButton>().Where(b=>b.Content is string s && s=="SMART / NVMe").ToArray();
                Check(subtabs.Length==1,"SMART tab");
                subtabs.Single().IsChecked=true;
                Render(view,prefix+"smart",900,940);
                var test = view.Reports.First(x=>x.Device.Kind==Kind.Disk);
                var scan = Storage.ReadPlan(512L << 30,true);
                for(int n=0;n<300;n++) scan.Map[n] = n==102 ? Block.Error : n%63==1 ? Block.Slow : Block.Read;
                test.Disk = scan with { Bytes=300L<<30 };
                view.Select(1);
                Render(view,prefix+"blocks",870,970);
                Check(DiagnosticsView.BuildReport([test]).Contains(" – " + (scan.Statistics!.Ends[102]-1) + " B"),"inclusive error range");
                test.LastMode = Mode.Benchmark;
                test.Speed = new DiskProgress(32L<<20,33L<<20,[]) { Benchmark = new(new(32,1048576,0.22),new(63,4096,0.008),32,128) };
                view.Select(1);
                Render(view,prefix+"rates",870,800);
                Check(!Descendants(view).OfType<BlockMap>().Any(x=>x.Visibility==Visibility.Visible)
                    && Descendants(view).OfType<TextBlock>().Any(x=>x.Text.Contains(L.T("Случайное чтение"))),"speed has its own tab");
                Descendants(view).OfType<RadioButton>().Single(b=>Equals(b.Content,L.T("Карта чтения"))).IsChecked=true;
                Render(view,prefix+"retained",870,970);
                Check(Descendants(view).OfType<BlockMap>().Any(x=>x.Visibility==Visibility.Visible),"map retained after speed test");
            }
            if (i==2)
            {
                var board=Descendants(view).OfType<RadioButton>().Single(b=>Equals(b.Content,L.T("Системная плата и BIOS")));
                board.IsChecked = true;
                Render(view,prefix+"board");
                Check(Descendants(view).OfType<TextBlock>().Any(x=>x.Text=="TEST BIOS"),"BIOS fields");
                Check(!L.IsEnglish || L.T("Сред.")=="Avg","sensor average");
            }
        }

        view.LoadReports([StorageChecks.Fixture]);
        tabs[1].IsChecked=true;
        Render(view,prefix+"offline");
        Check(!Descendants(view).OfType<Button>().Single(b=>Equals(b.Content,L.T("Быстрое чтение"))).IsEnabled, "offline drive");
        // Test-only devices. No hardware provider is called in these renders.
        var fixture = new Device(Kind.Gpu, "TEST GPU – A", "DXGI   ·   8 GiB", Verdict.Mismatch,
            "PCI PnP   10DE:1F06:12345678\nDXGI         1002:73BF:12345678");
        view.LoadReports([fixture, fixture with { Name = "TEST GPU – B", Verdict = Verdict.Unknown, Evidence = "—" },
            new Device(Kind.Disk, "TEST SSD", "ATA", Verdict.Match, "MODEL A / MODEL A")]);
        tabs[3].IsChecked = true;
        Render(view, prefix + "fixture");
        Check(Descendants(view).OfType<TextBlock>().Any(x => x.Text.Contains(L.T("Найдено несоответствие"))), "mismatch label");
        tabs[0].IsChecked = true;
        Render(view, prefix + "multiple");
        var charts = new Charts();
        charts.Plot(new Queue<Sample>(Enumerable.Range(0,40).Select(i => new Sample(i*2, 2000+i*30, i%8 == 0 ? null : 35+i))));
        var map = new BlockMap();
        map.Update(new(12345678,23456789,Enumerable.Range(0,96).Select(i => (Block)(i%4)).ToArray()));
        Render(new StackPanel { Children = { charts, map } }, prefix + "graphs");
        Console.WriteLine("All eight modules, release menus, charts, fixtures, seven tabs passed: " + prefix);
    }

    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i=0; i<VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root,i);
            yield return c;
            foreach (var d in Descendants(c)) yield return d;
        }
    }

    static void Render(FrameworkElement element, string file, int width = 870, int height = 660)
    {
        var root = new Border { Background = Theme.Brush("B.Window"), Child = element };
        TextElement.SetForeground(root,Theme.Brush("B.Text"));
        TextElement.SetFontFamily(root,(FontFamily)Application.Current.FindResource("F.Text"));
        TextElement.SetFontSize(root,14.5);
        root.Measure(new Size(width,height));
        root.Arrange(new Rect(0,0,width,height));
        root.UpdateLayout();
        if (L.IsEnglish && element is DiagnosticsView)
        {
            var labels = Descendants(element).OfType<TextBlock>().Select(t=>t.Text);
            Check(!labels.Any(s=>s.Any(c=>c is >= 'А' and <= 'я')),"Russian string in " + file);
        }
        var bitmap = new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file+".png");
        encoder.Save(stream);
        root.Child = null;
    }

    static async Task More()
    {
        Check(Ram.Budget(0, ulong.MaxValue) == 0 && Ram.Budget(ulong.MaxValue, 0) == 0 &&
              Ram.Budget(ulong.MaxValue, ulong.MaxValue) == 64*1048576 && Ram.Budget(512*1048576,ulong.MaxValue) == 32*1048576,"RAM cap");
        byte[] edid = new byte[128];
        Check(Displays.Parse(null).Valid == null && Displays.Parse(edid).Valid == false,"missing or bad EDID");
        Array.Fill(edid,(byte)255,1,6);
        edid[8]=4; edid[9]=67; edid[10]=0x34; edid[11]=0x12;
        edid[127]=unchecked((byte)-edid.Sum(b=>(int)b));
        var parsed = Displays.Parse(edid);
        Check(parsed.Valid == true && parsed.Id=="ABC1234", "EDID manufacturer");
        var rows = Enumerable.Range(1,6).Select(n=>new Report(new Device(Kind.Disk,"TEST "+n,"", Verdict.Unknown,""))).ToArray();
        using var cts = new CancellationTokenSource();
        int entered=0;
        var run = Checks.Run(rows, async (_,token) => {
            Interlocked.Increment(ref entered);
            await Task.Delay(TimeSpan.FromSeconds(3),token);
            return new Outcome("done",true);
        }, _=>{}, cts.Token);
        Check(entered==2,"parallelism");
        cts.Cancel();
        await run;
        Check(entered==2 && rows.All(r=>r.Result?.Text==L.T("Отменено")), "queue cancellation");
        await Checks.Run(rows, (r,_) => r==rows[0] ? throw new UnauthorizedAccessException() : Task.FromResult(new Outcome("done",true)), _=>{}, default);
        Check(rows[0].Result?.Success == null && rows.Skip(1).All(r=>r.Result?.Success==true),"isolated failure");
        var unavailable = await Checks.Test(rows[0].Device, Mode.Quick, 10, 5, new Progress<DiskProgress>(), new Progress<double>(), new Progress<Sample>(), default);
        Check(unavailable.Success == null && unavailable.Text == L.T("Чтение недоступно. Проверьте права, размер сектора и подключение."), "unavailable disk");
    }
}

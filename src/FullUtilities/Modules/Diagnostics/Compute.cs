using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Text.RegularExpressions;

namespace FullUtilities.Modules.Diagnostics;

internal static partial class Compute
{
    internal sealed record Pci(uint Vendor, uint Device, uint Subsystem)
    {
        public override string ToString() => $"{Vendor:X4}:{Device:X4}:{Subsystem:X8}";
    }

    private record Video(string Name, string Driver, Pci? Id, string? Date, string? Processor, string? Mode);
    private record Processor(string Name, string Maker, string Socket, string Id, int Cores, int Threads, int MaxClock,
        int Bus, int L2, int L3, int Width);

    // Keep unavailable providers separate. A failed temperature query must never
    // reuse the previous sample (including when a WMI provider stops responding).
    private static List<T> Query<T>(string ns, string wql, Func<Func<string,object?>,T> project)
    {
        var result = new List<T>();
        object? locator = null, services = null, rows = null;
        try
        {
            locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!)!;
            services = ((dynamic)locator).ConnectServer(".", ns);
            rows = ((dynamic)services).ExecQuery(wql, "WQL", 0);
            foreach (object row in (dynamic)rows)
            {
                try { result.Add(project(field => ((dynamic)row).Properties_.Item(field).Value)); }
                finally { Marshal.ReleaseComObject(row); }
            }
        }
        catch (Exception) { result.Clear(); }
        finally
        {
            if (rows != null) Marshal.ReleaseComObject(rows);
            if (services != null) Marshal.ReleaseComObject(services);
            if (locator != null) Marshal.ReleaseComObject(locator);
        }
        return result;
    }

    public static Device[] Discover()
    {
        var devices = new List<Device>();
        var cpus = Query<Processor>(@"root\cimv2",
            "SELECT Name,Manufacturer,SocketDesignation,ProcessorId,NumberOfCores,NumberOfLogicalProcessors,MaxClockSpeed,ExtClock,L2CacheSize,L3CacheSize,DataWidth FROM Win32_Processor",
            p => new Processor(((string?)p("Name"))?.Trim() ?? "CPU", (string?)p("Manufacturer") ?? "", (string?)p("SocketDesignation") ?? "",
                (string?)p("ProcessorId") ?? "", Convert.ToInt32(p("NumberOfCores")), Convert.ToInt32(p("NumberOfLogicalProcessors")), Convert.ToInt32(p("MaxClockSpeed")),
                Convert.ToInt32(p("ExtClock")), Convert.ToInt32(p("L2CacheSize")), Convert.ToInt32(p("L3CacheSize")), Convert.ToInt32(p("DataWidth"))));
        var (vendor, brand, signature, guest) = Identity();
        var board = BoardInfo();
        if (cpus.Count == 0 && brand.Length > 0) devices.Add(new(Kind.Cpu, brand, $"CPUID · {vendor} · {signature}",
            Verdict.Unknown, L.T("Нет данных Win32_Processor для сопоставления с CPUID."))
            { Specs = CpuInfo(null, vendor, brand, signature), Board = board });

        foreach (var p in cpus)
        {
            bool single = cpus.Count == 1;
            var topology = L.F("Сокет {0} · ядер {1} · потоков {2} · максимум WMI {3} МГц",
                p.Socket, p.Cores, p.Threads, p.MaxClock);
            var verdict = single ? CpuVerdict(p.Maker, p.Name, p.Id, vendor, brand, signature, guest) : Verdict.Unknown;
            string evidence = $"Win32_Processor · {p.Maker} · {p.Name} · {p.Id}\n";
            evidence += single ? $"CPUID · {vendor} · {brand} · EAX {signature}" :
                L.T("Несколько сокетов. CPUID и датчики нельзя однозначно связать с сокетом.");
            if (guest) evidence += "\n" + L.T("Обнаружен гипервизор. CPUID может быть виртуальным.");
            devices.Add(new(Kind.Cpu, single ? p.Name : $"{p.Socket} · {p.Name}",
                topology, verdict, evidence, single)
                { Specs = CpuInfo(p, vendor, brand, single ? signature : ""), Board = board });
        }

        var windows = Query<Video>(@"root\cimv2", "SELECT Name,DriverVersion,PNPDeviceID,DriverDate,VideoProcessor,VideoModeDescription FROM Win32_VideoController",
            p => new Video((string?)p("Name") ?? "GPU", (string?)p("DriverVersion") ?? "—", ParseId((string?)p("PNPDeviceID")),
                CimDate(p("DriverDate")), (string?)p("VideoProcessor"), (string?)p("VideoModeDescription")));
        List<ComputeGraphics.Adapter> adapters;
        try { adapters = ComputeGraphics.Discover(); }
        catch (Exception) { adapters = []; }

        foreach (var a in adapters)
        {
            // Do not attribute a driver to another board just because the PCI vendor matches.
            var peers = windows.Where(v => SameDevice(v.Id, a.Id)).ToList();
            Video? match = null;
            if (peers.Count == 1 && adapters.Count(x => SameDevice(x.Id, a.Id)) == 1)
                match = peers[0];
            else if (peers.Count == 0 && adapters.Count(x => x.Name == a.Name) == 1 && windows.Count(x => x.Name == a.Name) == 1)
                match = windows.First(x => x.Name == a.Name);
            if (match != null) windows.Remove(match);

            string type = a.Integrated switch
            {
                true => L.T("Встроенная (DXCore)"),
                false => L.T("Дискретная (DXCore)"),
                _ => L.T("Тип графики неизвестен")
            };
            var readings = L.F("{0} · драйвер {1}\nDXGI · выделено {2:N0} МиБ · общая системная память {3:N0} МиБ",
                type, match?.Driver ?? "—", a.Dedicated / 1048576d, a.Shared / 1048576d);
            var physical = a.Single ? a.PhysicalId : null;
            string evidence = "PCI · VEN:DEV:SUBSYS\n" +
                $"DXGI · {a.Name} · {a.Id}\nWDDM · {physical?.ToString() ?? "—"}\n" +
                $"Windows PnP · {match?.Name ?? "—"} · {match?.Id?.ToString() ?? "—"}";
            var verdict = Compare(a.Id, physical, match?.Id, match?.Name ?? a.Name, a.Name);
            if (new[] { physical, match?.Id }.Any(p => p is { Subsystem: > 0 } && p.Subsystem != a.Id.Subsystem))
                evidence += "\n" + L.T("SUBSYS отличается. Возможна другая ревизия OEM.");
            devices.Add(new(Kind.Gpu, $"{a.Name} · {a.Luid:X}", readings, verdict, evidence, a)
                { Specs = GpuInfo(a, match, type) });
        }
        foreach (var w in windows.Where(w => !adapters.Any(a => SameDevice(w.Id, a.Id))))
            devices.Add(new(Kind.Gpu, w.Name, L.F("Драйвер {0} · нет привязки к DXGI", w.Driver), Verdict.Unknown,
                $"Windows PnP · {w.Id?.ToString() ?? "—"}") { Specs = GpuInfo(null, w, null) });
        return devices.ToArray();
    }

    internal static Pci? ParseId(string? value)
    {
        var m = Regex.Match(value ?? "", @"^PCI\\VEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})(?:&SUBSYS_([0-9A-F]{8}))?", RegexOptions.IgnoreCase);
        uint Read(int i) => m.Groups[i].Success ? uint.Parse(m.Groups[i].Value, NumberStyles.HexNumber) : 0;
        return m.Success ? new(Read(1), Read(2), Read(3)) : null;
    }

    private static bool SameDevice(Pci? p, Pci q) => p?.Vendor == q.Vendor && p.Device == q.Device;

    internal static Verdict Compare(Pci dxgi, Pci? kernel, Pci? pnp, string name, string? dxgiName = null)
    {
        if (dxgi.Vendor is not (0x8086 or 0x10DE or 0x1002) || dxgi.Device == 0 ||
            Regex.IsMatch(name, @"virtual|vGPU|remote|hyper-v", RegexOptions.IgnoreCase)) return Verdict.Unknown;
        // DXGI and WDDM may share a driver. A positive verdict additionally needs
        // PCI enumeration. Never infer a unique SKU solely from the vendor name.
        if (kernel != null && !SameDevice(kernel, dxgi) || pnp != null && !SameDevice(pnp, dxgi))
            return Verdict.Mismatch;
        if (pnp == null) return Verdict.Unknown;
        uint maker = Regex.IsMatch(name, @"\b(NVIDIA|GeForce|Quadro)\b", RegexOptions.IgnoreCase) ? 0x10DEu :
            Regex.IsMatch(name, @"\b(AMD|Radeon)\b", RegexOptions.IgnoreCase) ? 0x1002u :
            Regex.IsMatch(name, @"\bIntel\b", RegexOptions.IgnoreCase) ? 0x8086u : 0;
        if (maker != 0 && maker != dxgi.Vendor) return Verdict.Mismatch;
        if (dxgiName != null && !name.Equals(dxgiName, StringComparison.OrdinalIgnoreCase))
        {
            // Only compare explicit product families and model numbers. Suffixes
            // (mobile, OEM and revisions) alone do not prove a discrepancy.
            static string Product(string s) => Regex.Replace(Regex.Match(s.ToUpperInvariant(),
                @"\b(?:(?:RTX|GTX|RX)\s*\d{3,4}|ARC\s*[AB]\d{3})\b").Value, @"\s+", "");
            var windowsProduct = Product(name);
            var driverProduct = Product(dxgiName);
            if (windowsProduct == "" || driverProduct == "") return Verdict.Unknown;
            if (windowsProduct != driverProduct) return Verdict.Mismatch;
        }
        if (maker == 0 || pnp.Subsystem != dxgi.Subsystem || kernel is { Subsystem: > 0 } && kernel.Subsystem != dxgi.Subsystem)
            return Verdict.Unknown;
        return Verdict.Match;
    }

    private static (string Vendor, string Brand, string Signature, bool Guest) Identity()
    {
        if (!X86Base.IsSupported) return ("", "", "", false);
        var (_, b, c, d) = X86Base.CpuId(0, 0);
        string Part(int i) => Encoding.ASCII.GetString(BitConverter.GetBytes(i));
        string brand = "";
        if ((uint)X86Base.CpuId(int.MinValue, 0).Eax >= 0x80000004u)
            for (int leaf = 2; leaf <= 4; leaf++)
            {
                var (w, x, y, z) = X86Base.CpuId(int.MinValue + leaf, 0);
                brand += Part(w) + Part(x) + Part(y) + Part(z);
            }
        var (eax, _, ecx, _) = X86Base.CpuId(1, 0);
        return (Part(b) + Part(d) + Part(c), brand.Trim('\0', ' '), $"{eax:X8}", ecx < 0);
    }

    internal static Verdict CpuVerdict(string maker, string name, string id, string vendor, string brand, string signature, bool guest)
    {
        if (guest || vendor.Length == 0 || maker.Length == 0 || brand.Length == 0 ||
            !Regex.IsMatch(id, "^[0-9a-fA-F]{16}$")) return Verdict.Unknown;
        if (!maker.Equals(vendor, StringComparison.OrdinalIgnoreCase) || !id.EndsWith(signature, StringComparison.OrdinalIgnoreCase))
            return Verdict.Mismatch;
        string Clean(string s) => Regex.Replace(s.ToUpperInvariant(), @"\(R\)|\(TM\)|[^A-Z0-9]", "");
        if (Clean(name) == Clean(brand)) return Verdict.Match;
        // Text variations alone (OEM labels, clock suffixes) are inconclusive.
        string Model(string s) => Regex.Match(s.ToUpperInvariant(), @"\b(?:I[3579]-|RYZEN [3579] (?:PRO )?)\d{4,5}[A-Z]{0,3}\b").Value;
        return Model(name) != "" && Model(brand) != "" && Model(name) != Model(brand) ? Verdict.Mismatch : Verdict.Unknown;
    }
}

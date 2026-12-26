using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using Microsoft.Win32;

namespace FullUtilities.Modules.Diagnostics;

internal static partial class Compute
{
    private sealed class Specs : List<(string Label, string Value)>
    {
        public void Field(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value) && value.Trim().ToLowerInvariant() is not
                ("default string" or "to be filled by o.e.m." or "system product name" or "unknown" or "n/a"))
                Add((label, value.Trim()));
        }
    }

    private static string? CimDate(object? source) =>
        source is string s && s.Length >= 8 && DateTime.TryParseExact(s[..8], "yyyyMMdd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date.ToString("d", L.Culture) : null;

    [DllImport("kernel32.dll")] private static extern bool GetFirmwareType(out uint firmware);
    [DllImport("kernel32.dll")] private static extern uint GetActiveProcessorCount(ushort group);

    private static (string, string)[] BoardInfo()
    {
        var specs = new Specs();
        foreach (var b in Query(@"root\cimv2", "SELECT Manufacturer, Product, Version FROM Win32_BaseBoard",
            p => (Maker: p("Manufacturer") as string, Product: p("Product") as string, Revision: p("Version") as string)))
        {
            specs.Field(L.T("Производитель платы"), b.Maker);
            specs.Field(L.T("Модель платы"), b.Product);
            specs.Field(L.T("Ревизия"), b.Revision);
        }

        foreach (var b in Query(@"root\cimv2",
            "SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate, SMBIOSMajorVersion, SMBIOSMinorVersion FROM Win32_BIOS",
            p => (Maker: p("Manufacturer") as string, Version: p("SMBIOSBIOSVersion") as string, Date: CimDate(p("ReleaseDate")),
                Major: Convert.ToInt32(p("SMBIOSMajorVersion")), Minor: Convert.ToInt32(p("SMBIOSMinorVersion")))))
        {
            specs.Field(L.T("Производитель BIOS"), b.Maker);
            specs.Field(L.T("Версия BIOS"), b.Version);
            specs.Field(L.T("Дата выпуска"), b.Date);
            if (b.Major > 0) specs.Field(L.T("Версия SMBIOS"), $"{b.Major}.{b.Minor}");
        }
        // A second view of firmware, not independent evidence. It may still be
        // readable if this account cannot connect to the local WMI service.
        try
        {
            using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            void Fallback(string label, string key)
            {
                if (!specs.Any(item => item.Label == label)) specs.Field(label, bios?.GetValue(key) as string);
            }
            Fallback(L.T("Производитель платы"), "BaseBoardManufacturer");
            Fallback(L.T("Модель платы"), "BaseBoardProduct");
            Fallback(L.T("Ревизия"), "BaseBoardVersion");
            Fallback(L.T("Производитель BIOS"), "BIOSVendor");
            Fallback(L.T("Версия BIOS"), "BIOSVersion");
            Fallback(L.T("Дата выпуска"), "BIOSReleaseDate");
        }
        catch (UnauthorizedAccessException) { }
        catch (System.Security.SecurityException) { }
        catch (System.IO.IOException) { }
        if (GetFirmwareType(out uint mode))
            specs.Field(L.T("Режим загрузки"), mode switch { 1 => "Legacy BIOS", 2 => "UEFI", _ => null });
        return specs.ToArray();
    }

    internal static (uint Family, uint Model, uint Stepping) DecodeSignature(uint eax)
    {
        uint family = (eax >> 8) & 15, model = (eax >> 4) & 15;
        if (family is 6 or 15) model |= (eax >> 12) & 0xF0;
        if (family == 15) family += (eax >> 20) & 255;
        return (family, model, eax & 15);
    }

    private static (string, string)[] CpuInfo(Processor? p, string vendor, string brand, string signature)
    {
        var specs = new Specs();
        specs.Field(L.T("Модель"), p?.Name ?? brand);
        specs.Field(L.T("Производитель"), p?.Maker ?? vendor);
        if (p != null)
        {
            specs.Field(L.T("Сокет"), p.Socket);
            if (p.Cores > 0 && p.Threads > 0) specs.Field(L.T("Ядра / потоки"), $"{p.Cores} / {p.Threads}");
            if (p.Width > 0) specs.Field(L.T("Разрядность"), L.F("{0}-бит", p.Width));
            if (p.MaxClock > 0) specs.Field(L.T("Максимум WMI"), L.F("{0} МГц", p.MaxClock));
            if (p.Bus > 0) specs.Field(L.T("Внешняя частота WMI"), L.F("{0} МГц", p.Bus));
            if (p.L2 > 0) specs.Field("L2 · WMI", L.F("{0:N0} КиБ", p.L2));
            if (p.L3 > 0) specs.Field("L3 · WMI", L.F("{0:N0} КиБ", p.L3));
            specs.Field("Processor ID", p.Id);
        }
        else if (GetActiveProcessorCount(ushort.MaxValue) is > 0 and var count)
            specs.Field(L.T("Логические процессоры"), count.ToString(L.Culture));
        if (X86Base.IsSupported && uint.TryParse(signature, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id))
        {
            var (family, model, stepping) = DecodeSignature(id);
            specs.Field("CPUID", $"0x{signature}");
            specs.Field(L.T("Семейство / модель / степпинг"), $"{family:X}h / {model:X}h / {stepping:X}h");
            AddCaches(specs, vendor);
            List<string> isa = [];
            if (Sse.IsSupported) isa.Add("SSE");
            if (Sse2.IsSupported) isa.Add("SSE2");
            if (Sse3.IsSupported) isa.Add("SSE3");
            if (Ssse3.IsSupported) isa.Add("SSSE3");
            if (Sse41.IsSupported) isa.Add("SSE4.1");
            if (Sse42.IsSupported) isa.Add("SSE4.2");
            if (Aes.IsSupported) isa.Add("AES");
            if (Avx.IsSupported) isa.Add("AVX");
            if (Avx2.IsSupported) isa.Add("AVX2");
            if (Avx512F.IsSupported) isa.Add("AVX-512F");
            if (Fma.IsSupported) isa.Add("FMA");
            if (Bmi1.IsSupported) isa.Add("BMI1");
            if (Bmi2.IsSupported) isa.Add("BMI2");
            if (Popcnt.IsSupported) isa.Add("POPCNT");
            specs.Field(L.T("Инструкции, доступные процессу"), string.Join(" · ", isa));
        }
        specs.Field(L.T("Датчики"), L.T("PDH · весь ЦП. Температура — максимум датчиков CPU в WMI LibreHardwareMonitor, если доступно."));
        return specs.ToArray();
    }

    // Deterministic cache parameters of a sampled logical processor. Do not
    // multiply by core count (shared caches and hybrid core types differ).
    private static void AddCaches(Specs specs, string vendor)
    {
        int leaf;
        if (vendor == "AuthenticAMD" && (uint)X86Base.CpuId(int.MinValue, 0).Eax >= 0x8000001D)
            leaf = int.MinValue + 0x1D;
        else if (vendor == "GenuineIntel" && X86Base.CpuId(0, 0).Eax >= 4) leaf = 4;
        else return;

        for (int i = 0; i < 16; i++)
        {
            var (eax, ebx, ecx, _) = X86Base.CpuId(leaf, i);
            int kind = eax & 31;
            if (kind == 0) break;
            int level = (eax >> 5) & 7;
            int ways = ((ebx >> 22) & 1023) + 1;
            int line = (ebx & 4095) + 1;
            int partitions = ((ebx >> 12) & 1023) + 1;
            if ((uint)ecx > 0xFFFFFF) continue;
            long bytes = (long)ways * line * partitions * (ecx + 1);
            string suffix = kind switch { 1 => "D", 2 => "I", _ => "" };
            specs.Field($"L{level}{suffix} · CPUID", L.F("{0:N0} КиБ · ассоциативность {1} · линия {2} Б", bytes / 1024d, ways, line));
        }
    }

    private static (string, string)[] GpuInfo(ComputeGraphics.Adapter? a, Video? v, string? type)
    {
        var specs = new Specs();
        specs.Field(L.T("Модель"), a?.Name ?? v?.Name);
        specs.Field(L.T("Тип"), type);
        specs.Field(L.T("Графический процессор"), v?.Processor);
        specs.Field("PCI · VEN:DEV:SUBSYS", (a?.Id ?? v?.Id)?.ToString());
        if (a != null)
        {
            specs.Field("LUID", $"0x{a.Luid:X}");
            specs.Field(L.T("Выделенная видеопамять DXGI"), L.F("{0:N0} МиБ", a.Dedicated / 1048576d));
            specs.Field(L.T("Общая память DXGI"), L.F("{0:N0} МиБ", a.Shared / 1048576d));
            specs.AddRange(a.Details);
        }
        specs.Field(L.T("Версия драйвера"), v?.Driver);
        specs.Field(L.T("Дата драйвера"), v?.Date);
        specs.Field(L.T("Текущий режим"), v?.Mode);
        if (a != null) specs.Field(L.T("Датчики"), L.T("PDH · самый загруженный движок. WDDM · частота узла 0 и температура адаптера 0."));
        return specs.ToArray();
    }
}

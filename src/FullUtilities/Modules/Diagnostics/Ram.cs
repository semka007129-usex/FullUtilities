using System.Runtime.InteropServices;
using FullUtilities.Services.Security;

namespace FullUtilities.Modules.Diagnostics;

internal static class Ram
{
    internal sealed record Module(string Slot, string Manufacturer, string PartNumber, long Bytes,
        string Type, string Form, int Speed, int Width)
    {
        internal (string Label, string Value)[] Fields() =>
        [
            (L.T("Объём"), Bytes > 0 ? $"{Bytes / 1073741824d:N1} GiB" : "—"),
            (L.T("Тип и формат"), $"{Type}   ·   {Form}"),
            (L.T("Скорость"), Speed is > 0 and < 65535 ? $"{Speed} MT/s" : "—"),
            (L.T("Ширина данных"), Width is > 0 and < 65535 ? $"{Width} bit" : "—"),
            (L.T("Производитель"), Manufacturer),
            (L.T("Номер детали"), PartNumber)
        ];
    }
    internal sealed record Inventory(ulong Total, ulong Available, Module[] Modules);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Size, Load;
        public ulong Total, Available, CommitLimit, CommitFree, Virtual, FreeVirtual, Extended;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    private const int MiB = 1 << 20;
    internal static double? LoadPercent() => Snapshot() is { Total: > 0, Load: <= 100 } s ? s.Load : null;

    private static MemoryStatus Snapshot()
    {
        var s = new MemoryStatus { Size = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref s) ? s : default;
    }

    internal static async Task<Device[]> Discover()
    {
        var s = Snapshot();
        var rows = await PowerShellRunner.RunJsonAsync("""
            Get-CimInstance Win32_PhysicalMemory | Select-Object DeviceLocator,Manufacturer,PartNumber,Capacity,ConfiguredClockSpeed,SMBIOSMemoryType,DataWidth,FormFactor | ConvertTo-Json -Compress
            """, TimeSpan.FromSeconds(10));
        var modules = new List<Module>();
        foreach (var m in rows.AsArray())
        {
            var type = m.Int("SMBIOSMemoryType") switch
            {
                18 => "DDR", 19 => "DDR2", 24 => "DDR3", 26 => "DDR4", 29 => "LPDDR3", 30 => "LPDDR4",
                34 => "DDR5", 35 => "LPDDR5", _ => "—"
            };
            string Value(string key) => m.Str(key)?.Trim() is { Length: > 0 } v ? v : "—";
            var form = m.Int("FormFactor") switch { 8 => "DIMM", 12 => "SO-DIMM", _ => "—" };
            modules.Add(new(Value("DeviceLocator"), Value("Manufacturer"), Value("PartNumber"),
                m.Long("Capacity"), type, form, m.Int("ConfiguredClockSpeed"), m.Int("DataWidth")));
        }
        var summary = s.Total > 0
            ? L.F("Windows · всего {0:N1} GiB, доступно {1:N1} GiB", s.Total / 1073741824d, s.Available / 1073741824d)
            : L.T("Показания Windows недоступны.");
        var readings = new List<string> { summary };
        if (modules.Count == 0) readings.Add(L.T("Данные модулей SMBIOS недоступны."));
        foreach (var m in modules)
            readings.Add($"#{readings.Count}  {m.Slot}   ·   " +
                string.Join("   ·   ", m.Fields().Select(f => $"{f.Label} {f.Value}")));
        return [new(Kind.Memory, L.T("Оперативная память"), string.Join("\n", readings), Verdict.Unknown,
            L.T("Win32_PhysicalMemory использует SMBIOS. Независимые данные SPD не получены. Объём Windows может исключать резерв оборудования."),
            new Inventory(s.Total, s.Available, modules.ToArray()))];
    }

    internal static int Budget(ulong available, ulong commitFree, bool extended = false) =>
        Math.Min(available, commitFree) < 256UL * MiB ? 0 :
        (int)Math.Min(extended ? 128UL : 64UL, Math.Min(available, commitFree) / (16 * MiB)) * MiB;

    internal static Outcome Check(IProgress<double> progress, CancellationToken token, bool extended = false)
    {
        token.ThrowIfCancellationRequested();
        var s = Snapshot();
        var bytes = Budget(s.Available, s.CommitFree, extended);
        if (bytes == 0) return new(L.T("Недостаточно свободной памяти или нет показаний."), null);
        try
        {
            return CheckBuffer(new uint[bytes / sizeof(uint)], progress, token, extended);
        }
        catch (OutOfMemoryException) { return new(L.T("Не удалось выделить буфер."), null); }
    }

    // У каждого слова свой ожидаемый шаблон. При чтении повторно вычисляем его
    // по индексу, не выделяя второй массив с эталонными данными.
    private static uint Expected(int pass, uint index) => pass switch
    {
        0 => 0xAAAAAAAA, 1 => 0x55555555,
        2 => index, 3 => ~index,
        4 => 0, 5 => uint.MaxValue,
        6 => 1u << (int)(index % 32), 7 => ~(1u << (int)(index % 32)),
        8 => 0x00FF00FF, 9 => 0xFF00FF00,
        10 => unchecked(index * 0x9E3779B9u), 11 => ~unchecked(index * 0x9E3779B9u),
        _ => throw new ArgumentOutOfRangeException(nameof(pass))
    };

    internal static Outcome CheckBuffer(uint[] data, IProgress<double> progress, CancellationToken token, bool extended)
    {
        ArgumentOutOfRangeException.ThrowIfZero(data.Length);
        int passes = extended ? 12 : 4;
        int lastPercent = -1;
        for (int pass = 0; pass < passes; pass++)
        for (int phase = 0; phase <= 1; phase++)
        for (int start = 0; start < data.Length; start += MiB / sizeof(uint))
        {
            token.ThrowIfCancellationRequested();
            int end = Math.Min(data.Length, start + MiB / sizeof(uint));
            for (int i = start; i < end; i++)
            {
                uint value = Expected(pass, (uint)i);
                if (phase == 0) data[i] = value;
                else if (data[i] != value)
                    return new(L.F("Шаблон {0} · смещение {1} Б в буфере. Ожидалось {2:X8}, прочитано {3:X8}.",
                        pass + 1, i * sizeof(uint), value, data[i]), false);
            }
            var fraction = (pass * 2 + phase + (double)end / data.Length) / (2 * passes);
            if ((int)(fraction * 100) <= lastPercent) continue;
            lastPercent = (int)(fraction * 100);
            progress.Report(fraction);
        }
        token.ThrowIfCancellationRequested();
        return new(L.F("Буфер {0} MiB · проверено шаблонов без расхождений — {1}.",
            data.Length * sizeof(uint) / MiB, passes), true);
    }
}

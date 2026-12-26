using System.Runtime.InteropServices;

namespace FullUtilities.Modules.Diagnostics;

internal static partial class Compute
{
    private static readonly Lazy<Counters> Pdh = new(() => new());
    private static readonly SemaphoreSlim SensorSlot = new(1, 1);

    public static Sample Measure(Device device)
    {
        try
        {
            if (device.Kind == Kind.Cpu)
            {
                var sample = Pdh.Value.Cpu();
                if (device.Handle is true && SensorSlot.Wait(0))
                {
                    // Bound optional WMI latency, including when a provider disappears
                    // mid-request. A late value is discarded and cannot feed the test.
                    var reading = Task.Run(() =>
                    {
                        try { return CpuSensors(); }
                        finally { SensorSlot.Release(); }
                    });
                    if (reading.Wait(1000))
                    {
                        var sensors = reading.Result;
                        var temperature = HardwareSensors.Temperature(sensors);
                        sample = sample with { Celsius = temperature, Extra = [..sample.Extra, ..sensors] };
                    }
                }
                return sample;
            }
            if (device.Handle is ComputeGraphics.Adapter adapter)
            {
                var (load, counters) = Pdh.Value.Gpu(adapter.Luid);
                var sample = ComputeGraphics.Measure(adapter.Luid, load);
                return sample with { Extra = [..sample.Extra, ..counters, ..HardwareSensors.Gpu(adapter.Name)] };
            }
        }
        catch (Exception) { }
        return new(null, null, null);
    }

    private static (string Label, string Unit, double? Value)[] CpuSensors()
    {
        var direct = HardwareSensors.Cpu();
        if (HardwareSensors.Temperature(direct).HasValue) return direct;
        // ACPI thermal zones may represent the chassis, board, battery etc.
        // Accept only explicitly identified CPU sensors from a running provider.
        var readings = Query(@"root\LibreHardwareMonitor",
            "SELECT Parent,Name,SensorType,Value FROM Sensor WHERE Parent='/amdcpu/0' OR Parent='/intelcpu/0'",
            r => (Parent: r("Parent") as string, Name: r("Name") as string, Type: r("SensorType") as string,
                Value: r("Value") is { } v ? Convert.ToDouble(v) : (double?)null));
        List<(string, string, double?)> sensors = [];
        foreach (var s in readings)
        {
            if (s.Parent is not ("/amdcpu/0" or "/intelcpu/0") || string.IsNullOrWhiteSpace(s.Name)) continue;
            string? unit = s.Type switch
            {
                "Temperature" when s.Value is > 0 and <= 150 => "°C",
                "Power" when s.Value is > 0 and < 2000 => L.T("Вт"),
                "Voltage" when s.Value is > 0 and < 5 => L.T("В"),
                "Clock" when s.Value is > 0 and < 20000 => L.T("МГц"),
                _ => null
            };
            if (unit != null) sensors.Add(("CPU · WMI · " + s.Name, unit, s.Value));
        }
        return [..direct, ..sensors];
    }

    internal static double?[] ThreadLoads(IEnumerable<(string Name, double? Value)> counters)
    {
        var threads = new SortedDictionary<(int, int), double?>();
        foreach (var (name, value) in counters)
        {
            var pair = name.Split(',');
            if (pair.Length != 2 || !int.TryParse(pair[0], out int node) || !int.TryParse(pair[1], out int index)) continue;
            threads[(node, index)] = value is { } v && double.IsFinite(v) ? Math.Clamp(v, 0, 100) : null;
        }
        return threads.Values.ToArray();
    }

    // Sum processes on each physical engine. Report the busiest engine per
    // engine type. Summing independent engines could exceed 100%.
    internal static (double? Peak, Dictionary<string, double> Types) EngineLoads(
        IEnumerable<(string Name, double? Value)> counters, string prefix)
    {
        var sums = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in counters)
        {
            if (value is not { } v || !double.IsFinite(v)) continue;
            int start = name.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (start < 0) continue;
            var key = name[start..].Split('#')[0];
            sums[key] = sums.GetValueOrDefault(key) + v;
        }
        var types = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        const string marker = "_engtype_";
        foreach (var (name, value) in sums)
        {
            int index = name.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index < 0) continue;
            string type = name[(index + marker.Length)..];
            types[type] = Math.Max(types.GetValueOrDefault(type), Math.Clamp(value, 0, 100));
        }
        return (sums.Count == 0 ? null : Math.Clamp(sums.Values.Max(), 0, 100), types);
    }

    // One process-wide PDH query, shared by all logical processors and adapters.
    private sealed class Counters
    {
        private readonly nint _query, _load, _clock, _gpu, _threads, _privileged, _interrupts, _queue, _switches;
        private readonly nint _dedicated, _shared, _committed;
        private long _last;
        private bool _ready;
        private const uint Format = 0x8200; // PDH_FMT_DOUBLE | PDH_FMT_NOCAP100

        public Counters()
        {
            if (PdhOpenQuery(null, 0, out _query) != 0) return;
            _load = Add(@"\Processor Information(_Total)\% Processor Time");
            _threads = Add(@"\Processor Information(*)\% Processor Time");
            _clock = Add(@"\Processor Information(_Total)\Processor Frequency");
            _privileged = Add(@"\Processor Information(_Total)\% Privileged Time");
            _interrupts = Add(@"\Processor Information(_Total)\Interrupts/sec");
            _queue = Add(@"\System\Processor Queue Length");
            _switches = Add(@"\System\Context Switches/sec");
            _gpu = Add(@"\GPU Engine(*)\Utilization Percentage");
            _dedicated = Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
            _shared = Add(@"\GPU Adapter Memory(*)\Shared Usage");
            _committed = Add(@"\GPU Adapter Memory(*)\Total Committed");
            Collect();
        }

        private nint Add(string path) => PdhAddEnglishCounter(_query, path, 0, out var h) == 0 ? h : 0;

        private void Collect()
        {
            if (_query == 0 || _last != 0 && Environment.TickCount64 - _last < 400) return;
            _last = Environment.TickCount64;
            _ready = PdhCollectQueryData(_query) == 0;
        }

        private double? Value(nint counter) => _ready && counter != 0 &&
            PdhGetFormattedCounterValue(counter, Format, out _, out var data) == 0 && data.Status <= 1 &&
            double.IsFinite(data.Number) ? data.Number : null;

        public Sample Cpu()
        {
            lock (this)
            {
                Collect();
                var mhz = Value(_clock);
                return new(Value(_load) is double v ? Math.Clamp(v, 0, 100) : null, mhz > 0 ? mhz : null, null)
                {
                    Threads = ThreadLoads(Items(_threads)),
                    Extra =
                    [
                        (L.T("Привилегированное время"), "%", Value(_privileged)),
                        (L.T("Прерывания"), L.T("в секунду"), Value(_interrupts)),
                        (L.T("Переключения контекста"), L.T("в секунду"), Value(_switches)),
                        (L.T("Очередь процессора"), L.T("потоков"), Value(_queue))
                    ]
                };
            }
        }

        public (double? Load, (string Label, string Unit, double? Value)[] Extra) Gpu(long luid)
        {
            lock (this)
            {
                Collect();
                string prefix = $"luid_0x{(uint)(luid >> 32):x8}_0x{(uint)luid:x8}_phys_";
                double? MiB(nint counter)
                {
                    var values = Items(counter).Where(c => c.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray();
                    return values.Length == 0 || values.Any(c => c.Value == null) ? null : values.Sum(c => c.Value) / 1048576d;
                }
                var (peak, types) = EngineLoads(Items(_gpu), prefix);
                var unit = L.T("МиБ");
                List<(string, string, double?)> extra =
                [
                    (L.T("Выделенная память занята"), unit, MiB(_dedicated)),
                    (L.T("Общая память занята"), unit, MiB(_shared)),
                    (L.T("Память GPU (Committed)"), unit, MiB(_committed))
                ];
                foreach (var (type, usage) in types) extra.Add(($"GPU · {type}", "%", usage));
                return (peak, extra.ToArray());
            }
        }

        private IEnumerable<(string Name, double? Value)> Items(nint counter)
        {
            if (!_ready || counter == 0) yield break;
            uint size = 0;
            if (PdhGetFormattedCounterArray(counter, Format, ref size, out _, 0) != 0x800007D2 || size is 0 or > 16777216)
                yield break;
            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArray(counter, Format, ref size, out var count, buffer) != 0) yield break;
                int itemSize = IntPtr.Size + Marshal.SizeOf<Data>();
                for (int i = 0; i < count; i++)
                {
                    var ptr = buffer + i * itemSize;
                    var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(ptr)) ?? "";
                    var value = Marshal.PtrToStructure<Data>(ptr + IntPtr.Size);
                    yield return (name, value.Status <= 1 && double.IsFinite(value.Number) ? value.Number : null);
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct Data
        {
            [FieldOffset(0)] public uint Status;
            [FieldOffset(8)] public double Number;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhOpenQuery(string? source, nint user, out nint query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounter(nint query, string path, nint user, out nint handle);
        [DllImport("pdh.dll")] private static extern int PdhCollectQueryData(nint query);
        [DllImport("pdh.dll")] private static extern int PdhGetFormattedCounterValue(nint handle, uint format, out uint type, out Data data);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhGetFormattedCounterArray(nint handle, uint format, ref uint size, out uint count, nint buffer);
    }
}

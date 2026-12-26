using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;

namespace FullUtilities.Modules.Diagnostics;

// LHM owns process-wide mutexes. Serialize sampling, initialization and shutdown.
internal static class HardwareSensors
{
    private static readonly object Gate = new();
    private static Computer? _computer;
    private static bool _cpu, _gpu, _board;
    private static readonly SemaphoreSlim GpuSlot = new(1,1);
    internal static bool Installed
    {
        get
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
                return key != null;
            }
            catch { return false; }
        }
    }

    private static Computer Open()
    {
        if (_computer != null) return _computer;
        var computer = new Computer();
        computer.Open();
        return _computer = computer;
    }

    internal static void Close()
    {
        lock (Gate)
        {
            try { _computer?.Close(); } catch { }
            _computer = null;
            _cpu = _gpu = _board = false;
        }
    }

    internal static (string Label,string Unit,double? Value)[] Cpu()
    {
        if (!Installed) return [];
        lock (Gate)
        {
            try
            {
                var pc = Open();
                if (!_cpu) { pc.IsCpuEnabled = true; _cpu = true; }
                var cpus = pc.Hardware.Where(h=>h.HardwareType == HardwareType.Cpu).ToArray();
                if (cpus.Length != 1) return [];
                var values = Read(cpus[0],"CPU").ToList();
                try
                {
                    if (!_board) { pc.IsMotherboardEnabled = true; _board = true; }
                    foreach (var board in pc.Hardware.Where(h=>h.HardwareType==HardwareType.Motherboard))
                        values.AddRange(Read(board,"MB"));
                }
                catch { /* Board sensors are optional. */ }
                return values.ToArray();
            }
            catch { return []; }
        }
    }

    internal static (string Label,string Unit,double? Value)[] Gpu(string name)
    {
        if (!GpuSlot.Wait(0)) return [];
        var work = Task.Run(() =>
        {
            try
            {
                lock (Gate)
                {
                    var pc = Open();
                    if (!_gpu) { pc.IsGpuEnabled = true; _gpu = true; }
                    var adapters = pc.Hardware.Where(h=>h.HardwareType.ToString().StartsWith("Gpu",StringComparison.Ordinal)
                        && string.Equals(h.Name.Trim(),name.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (adapters.Length==1) return Read(adapters[0],"GPU").ToArray();
                }
            }
            catch { }
            finally { GpuSlot.Release(); }
            return Array.Empty<(string Label,string Unit,double? Value)>();
        });
        return work.Wait(350) ? work.Result : [];
    }

    private static IEnumerable<(string Label,string Unit,double? Value)> Read(IHardware hardware,string source)
    {
        hardware.Update();
        foreach (var s in hardware.Sensors)
        {
            if (s.Value is not float value || !float.IsFinite(value)) continue;
            var unit = s.SensorType switch
            {
                SensorType.Temperature when value is > 0 and <= 150 => "°C",
                SensorType.Fan when value is >= 0 and < 50000 => "RPM",
                SensorType.Clock when value is > 0 and < 30000 => L.T("МГц"),
                SensorType.Voltage when value is > 0 and < 25 => L.T("В"),
                SensorType.Power when value is >= 0 and < 3000 => L.T("Вт"),
                _ => null
            };
            if (unit != null) yield return ($"{source} · {s.Name}",unit,value);
        }
        foreach (var child in hardware.SubHardware)
            foreach (var item in Read(child,source+" · "+child.Name)) yield return item;
    }

    internal static double? Temperature(IEnumerable<(string Label,string Unit,double? Value)> readings) =>
        readings.Where(r=>r.Label.StartsWith("CPU · ",StringComparison.Ordinal) && r.Unit=="°C" &&
            r.Value is >= 5 and <= 150).Select(r=>r.Value).Max();
}

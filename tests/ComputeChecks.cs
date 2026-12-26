namespace FullUtilities.Modules.Diagnostics;

internal static class ComputeChecks
{
    private sealed class Capture : IProgress<Sample>
    {
        public readonly List<Sample> Samples = [];
        public void Report(Sample sample) => Samples.Add(sample);
    }

    public static async Task Run()
    {
        static void Check(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException(detail);
        }

        Check(Compute.DecodeSignature(0x00810F81) == (0x17u, 0x18u, 1u), "AMD extended family and model");
        Check(Compute.DecodeSignature(0x000906EA) == (6u, 0x9Eu, 10u), "Intel extended model");
        var loads = Compute.ThreadLoads([("_Total", 70), ("0,_Total", 70), ("1,0", 27), ("0,10", 50),
            ("0,2", null), ("0,0", 125), ("0,1", -1)]);
        Check(loads.SequenceEqual(new double?[] {100, 0, null, 50, 27}), "Sorted thread samples without totals");
        var (peak, types) = Compute.EngineLoads([
            ("pid_2_luid_a_phys_0_eng_0_engtype_3D", 21),
            ("pid_3_luid_a_phys_0_eng_0_engtype_3D", 33),
            ("pid_3_luid_a_phys_0_eng_1_engtype_3D", 44),
            ("pid_3_luid_a_phys_0_eng_2_engtype_Copy", 61),
            ("pid_4_luid_b_phys_0_eng_0_engtype_3D", 98)], "luid_a_phys_");
        Check(peak == 61 && types["3D"] == 54 && types["Copy"] == 61, "Peak engines isolated by LUID");
        Check(Compute.EngineLoads([("pid_2_luid_a_phys_0_eng_0_engtype_3D", null)], "luid_a_phys_").Peak == null,
            "Unavailable GPU counters");

        var id = new Compute.Pci(0x10DE, 0x1F06, 0x3FF11458);
        var other = id with { Device = 0x2222 };
        Check(Compute.ParseId(@"PCI\VEN_10DE&DEV_1F06&SUBSYS_3FF11458&REV_A1") == id, "PCI parser");
        Check(Compute.Compare(id, id, id, "NVIDIA GeForce") == Verdict.Match, "PCI match");
        Check(Compute.Compare(id, other, id, "NVIDIA") == Verdict.Mismatch, "WDDM mismatch");
        Check(Compute.Compare(id, id, other, "NVIDIA") == Verdict.Mismatch, "PnP mismatch");
        Check(Compute.Compare(id, id, id, "AMD Radeon") == Verdict.Mismatch, "Caption mismatch");
        Check(Compute.Compare(id, id, id, "NVIDIA RTX 4090", "GeForce RTX 2060") == Verdict.Mismatch, "SKU mismatch");
        Check(Compute.Compare(id, id, id with { Subsystem = 42 }, "NVIDIA") == Verdict.Unknown, "OEM revision");
        Check(Compute.Compare(id, id, null, "NVIDIA") == Verdict.Unknown, "Missing PCI evidence");
        Check(Compute.CpuVerdict("AuthenticAMD", "AMD Ryzen 5 5600", "0123456789ABCDEF",
            "AuthenticAMD", "AMD Ryzen 5 4600", "89ABCDEF", false) == Verdict.Mismatch, "CPUID mismatch");
        Check(Compute.CpuVerdict("AuthenticAMD", "AMD Ryzen 5 5600", "0123456789ABCDEF",
            "AuthenticAMD", "AMD Ryzen 5 4600", "89ABCDEF", true) == Verdict.Unknown, "Hypervisor");

        // No real device, CPU arithmetic or D3D workload in this suite.
        var capture = new Capture();
        int calls = 0;
        var duration = TimeSpan.FromSeconds(4);
        var result = await Compute.GuardedAsync(duration, () => new(null, null, double.NaN),
            () => calls++, _ => calls++, capture, default);
        Check(calls == 0 && result.Success == null, "Invalid sensor at startup");

        var values = new Queue<double?>([45, 54, null]);
        result = await Compute.GuardedAsync(duration, () => new(5, 800, values.Dequeue()),
            () => { }, _ => calls++, capture, default);
        Check(calls == 5 && result.Success == null && capture.Samples.Last().Celsius == null, "Telemetry loss");

        calls = 0;
        values = new Queue<double?>([45, 75]);
        result = await Compute.GuardedAsync(duration, () => new(5, 800, values.Dequeue()),
            () => { }, _ => calls++, capture, default);
        Check(calls == 0 && result.Success == false, "Temperature limit during initialization");

        using var cancel = new CancellationTokenSource();
        result = await Compute.GuardedAsync(duration, () => new(5, 800, 42),
            () => { }, _ => { calls++; cancel.Cancel(); }, capture, cancel.Token);
        Check(calls == 1 && result.Success == null, "Manual stop");
        calls = 0;
        result = await Compute.GuardedAsync(TimeSpan.FromMilliseconds(350), () => new(5, 800, 42),
            () => { }, _ => calls++, capture, default);
        Check(calls is > 0 and <= 5 && result.Success == true, "Deadline");
        Check((await Compute.StressAsync(new(Kind.Cpu, "test", "", Verdict.Unknown, "", true),
            30, 95, capture, default)).Success == null, "Disallowed intensity");
    }
}

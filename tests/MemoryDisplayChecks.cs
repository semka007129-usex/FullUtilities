namespace FullUtilities.Modules.Diagnostics;

internal static class MemoryDisplayChecks
{
    private const int MiB = 1 << 20;

    internal static Device Fixture => new(Kind.Memory, "TEST RAM", "32 GiB", Verdict.Unknown, "SMBIOS / SPD —",
        new Ram.Inventory(32UL << 30, 20UL << 30,
        [
            new("DIMM A2", "Test Memory", "TEST-16G-A", 16L << 30, "DDR5", "DIMM", 5600, 64),
            new("DIMM B2", "Test Memory", "TEST-16G-B", 16L << 30, "DDR5", "DIMM", 5600, 64)
        ]));

    private sealed class Sink(Action<double> handle) : IProgress<double>
    {
        public void Report(double value) => handle(value);
    }

    private static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    internal static void Run()
    {
        Require(Ram.Budget(ulong.MaxValue, ulong.MaxValue, true) == 128 * MiB, "extended memory cap");
        Require(Ram.Budget(ulong.MaxValue, 512UL * MiB, true) == 32 * MiB, "commit cap");
        Require(Ram.Budget(255UL * MiB, ulong.MaxValue, true) == 0, "avoid low memory");
        foreach (bool extended in new[] { false, true })
        {
            double previous = 0;
            var data = new uint[MiB / sizeof(uint)];
            var patterns = new HashSet<(uint,uint,uint)>();
            var progress = new Sink(next =>
            {
                Require(next > previous && next <= 1, "memory progress");
                previous = next;
                patterns.Add((data[0], data[1], data[32]));
            });
            Require(Ram.CheckBuffer(data, progress, default, extended).Success == true && previous == 1, "memory check");
            Require(patterns.Count == (extended ? 12 : 4), "distinct memory patterns");
            var mismatch = Ram.CheckBuffer(data, new Sink(_ => data[17] ^= 1), default, extended);
            Require(mismatch.Success == false && mismatch.Text.Contains("68"), "byte offset of buffer mismatch");
            using var cancel = new CancellationTokenSource();
            try
            {
                Ram.CheckBuffer(data, new Sink(_ => cancel.Cancel()), cancel.Token, extended);
                throw new InvalidOperationException("memory check ignored cancellation");
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        }
        var screens = Enum.GetValues<ScreenTest>();
        Require(screens.Select(DisplayPattern.Title).Distinct().Count() == 12 &&
            screens.All(t => !string.IsNullOrWhiteSpace(DisplayPattern.Hint(t))), "display test catalog");
        Require(Displays.Marks(Fixture).Count == 0, "absence of monitor target");
    }
}

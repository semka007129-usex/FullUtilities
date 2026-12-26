namespace FullUtilities.Modules.Diagnostics;

internal enum Kind { Disk, Cpu, Gpu, Memory, Monitor }
internal enum Verdict { Unknown, Match, Mismatch }
internal sealed record Device(Kind Kind, string Name, string Readings, Verdict Verdict, string Evidence, object? Handle = null)
{
    internal (string Label, string Value)[] Specs { get; init; } = [];
    internal (string Label, string Value)[] Board { get; init; } = [];
}
internal sealed record Outcome(string Text, bool? Success);
internal enum Block { Pending, Read, Slow, Error }
internal record DiskProgress(long Bytes, long Total, Block[] Map)
{
    public ReadStats? Statistics { get; init; }
    public ReadBenchmark? Benchmark { get; init; }
}
internal sealed record Sample(double? Load, double? MHz, double? Celsius)
{
    internal (string Label, string Unit, double? Value)[] Extra { get; init; } = [];
    internal double?[] Threads { get; init; } = [];
    internal DateTime Time { get; init; } = DateTime.Now;
}

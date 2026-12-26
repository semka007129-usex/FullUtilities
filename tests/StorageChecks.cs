using System.IO;
using System.Text;
using FullUtilities.Services.Security;

namespace FullUtilities.Modules.Diagnostics;

internal static class StorageChecks
{
    internal static Device Fixture
    {
        get
        {
            byte[] data = new byte[512], limits = new byte[512];
            data[0] = limits[0] = 1;
            byte[] ids = [0x01,0x04,0x05,0x09,0x0C,0xC2,0xC5,0xC6,0xC7,0xF1,0xF2];
            for (int i = 0; i < ids.Length; i++)
            {
                int p = 2 + i * 12;
                data[p] = limits[p] = ids[i];
                data[p + 3] = 100;
                data[p + 4] = 98;
                data[p + 5] = ids[i] switch { 0xC2 => 34, 0x0C => 54, 0x09 => 126, _ => 0 };
                limits[p + 1] = ids[i] == 5 ? (byte)36 : (byte)0;
            }
            data[^1] = unchecked((byte)-data.Sum(b => b));
            limits[^1] = unchecked((byte)-limits.Sum(b => b));
            var row = System.Text.Json.JsonSerializer.SerializeToElement(new
            {
                letters = "T:", fw = "T3.1", serial = "TEST-ONLY", sector = 512, physicalSector = 4096,
                partitions = 2, style = "GPT", size = 512000000000L, geometry = 511999000000L, temp = 34, hours = 126,
                wear = 2, read = 0, write = 0, attributes = data, thresholds = limits
            });
            var info = Storage.BuildPassport(row, "TEST", null, "SSD", "SATA", "TEST", 512000000000, [], []);
            var target = new Storage.Disk("TEST", null, 512000000000, 512, true, info);
            return new Device(Kind.Disk, "TEST SSD 512 GB   ·   T:", "TEST", Verdict.Mismatch,
                "Windows: TEST A001   ·   ATA IDENTIFY: TEST B002", target) { Specs = info.Fields };
        }
    }

    private sealed class Sink : IProgress<DiskProgress>
    {
        public readonly List<DiskProgress> Updates = [];
        public DiskProgress Last => Updates[^1];
        public void Report(DiskProgress value) => Updates.Add(value);
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }

    public static async Task Run()
    {
        // Run the production inventory script in Windows PowerShell, with no external device queries.
        const string providers = """
            function Get-PhysicalDisk { [pscustomobject]@{Size=4096; UniqueId='A'; MediaType='SSD'} }
            function Get-Disk { [pscustomobject]@{Number=0; Size=4096; UniqueId='A'; HealthStatus='Healthy'; BusType='SATA'; LogicalSectorSize=512} }
            function Get-Partition { [pscustomobject]@{DiskNumber=0; DriveLetter='T'} }
            function Get-CimInstance ($ClassName, $Namespace) {
                if ($ClassName -ne 'Win32_DiskDrive') { return }
                [pscustomobject]@{Index=0; Model='TEST A'}
                [pscustomobject]@{Index=1; Model='TEST B'; InterfaceType='USB'; BytesPerSector=4096}
            }
            function Get-StorageReliabilityCounter { [pscustomobject]@{Temperature=34} }
            """;
        var records = (await PowerShellRunner.RunJsonAsync(providers + "\n" + Storage.Inventory)).AsArray().ToArray();
        Check(records.Length == 2 && records[0].Str("letters") == "T:" && records[0].Str("media") == "SSD" && records[0].Int("temp") == 34 &&
            records[0].GetProperty("status").GetInt32() == 0 && records[1].Str("bus") == "USB" &&
            records[1].GetProperty("status").ValueKind == System.Text.Json.JsonValueKind.Null &&
            records[1].Int("sector") == 4096 && records[1].Int("temp") == 0, "PowerShell disk inventory with limited data");
        Check(Storage.CompareModels("NVMe A-1234 SCSI Disk Device", "A1234") == Verdict.Match, "Normalize disk name");
        Check(Storage.CompareModels("Vendor DEV123", "Vendor DEV321") == Verdict.Mismatch, "Different disk model");
        Check(Storage.CompareModels("Vendor DEV123 OEM", "Vendor DEV123") == Verdict.Unknown, "OEM suffix");
        Check(Storage.CompareModels("USB", "") == Verdict.Unknown, "No IDENTIFY");
        byte[] identify = new byte[512];
        Encoding.ASCII.GetBytes("S1S243").CopyTo(identify, 54);
        Check(StorageNative.ParseModel(identify, false) == "1S2S34", "ATA word order");
        Array.Clear(identify);
        Encoding.ASCII.GetBytes("NVME 2280").CopyTo(identify, 24);
        Check(StorageNative.ParseModel(identify, true) == "NVME 2280", "NVMe model offset");
        byte[] ata = new byte[516];
        ata[6] = 0xC5;
        ata[11] = 9;
        Check(Storage.AtaCounters(ata) == null, "Reject ATA table with bad checksum");
        ata[^1] = 256 - 0xC5 - 9;
        Check(Storage.AtaCounters(ata)?.Contains("C5 = 9") == true, "ATA raw counter");
        var fixture = (Storage.Disk)Fixture.Handle!;
        Check(fixture.Info.Rows.Single(r => r.Id == "05") is { Current: "100", Worst: "98", Threshold: "36" },
            "SMART thresholds matched by attribute");
        Check(Storage.AtaRows(ata[4..], []).Single().Threshold == "—", "No thresholds");

        byte[] log = new byte[512];
        Check(Storage.ParseNvme(log) == null, "Reject empty SMART");
        log[1] = 54; log[2] = 1; log[5] = 12; log[128] = 70; log[160] = 6;
        string parsed = Storage.ParseNvme(log)!;
        Check(Storage.NvmeRows(log).Single(x => x.Id == "A0") is { Warning: true, Raw: "6" }, "NVMe media errors");
        Check(parsed.Contains("37 °C") && parsed.Contains("12 %") && parsed.Contains("70") && parsed.Contains("6"), "SMART fields");

        const int unit = Storage.Chunk;
        var sink = new Sink();
        var offsets = new List<long>();
        ValueTask<int> Read(long at, int requested, CancellationToken _)
        {
            offsets.Add(at);
            return ValueTask.FromResult(requested);
        }
        var result = await Storage.ScanRanges(2 * unit + 512, true, Read, sink, default);
        Check(result.Success == true && sink.Last.Bytes == 2 * unit + 512 &&
            offsets.SequenceEqual([0L, unit, 2 * unit]) && sink.Last.Map.All(b => b == Block.Read), "Full scan including tail");
        Check(sink.Updates[0].Map.All(b => b == Block.Pending), "Progress snapshots isolated");
        offsets.Clear();
        const long capacity = 4L * 1024 * 1024 * unit + 4096;
        var plan = Storage.ReadPlan(capacity, true);
        Check(plan.Map.Length == 512 && plan.Map.All(x => x == Block.Pending) &&
            plan.Statistics!.Starts[0] == 0 && plan.Statistics.Ends[^1] == capacity &&
            plan.Statistics.Ends.SkipLast(1).SequenceEqual(plan.Statistics.Starts.Skip(1)), "Continuous full map");
        result = await Storage.ScanRanges(capacity, false, Read, sink, default);
        Check(offsets.SequenceEqual(Storage.ReadPlan(capacity, false).Statistics!.Starts), "Preview matches actual requests");
        Check(result.Success == true && sink.Last.Bytes == 96 * unit && sink.Last.Total == 96 * unit &&
            offsets.Count == 96 && offsets[0] == 0 && offsets[^1] == capacity - unit &&
            offsets.All(o => o % 4096 == 0) && offsets.SequenceEqual(offsets.Distinct().Order()), "Sampled 4 TiB drive");

        result = await Storage.ScanRanges(unit * 8, true, (at, _, _) =>
            at == 0 ? ValueTask.FromResult(512) : throw new IOException(), sink, default);
        Check(result.Success == false && sink.Last.Bytes == 512 && sink.Last.Map.Take(3).All(b => b == Block.Error)
            && sink.Last.Map.Skip(3).All(b => b == Block.Pending), "Partial read and fail-stop");
        result = await Storage.ScanRanges(unit, true, async (_, n, ct) =>
        {
            await Task.Delay(280, ct);
            return n;
        }, sink, default);
        Check(result.Success == true && sink.Last.Map[0] == Block.Slow, "Slow read is not a failure");
        Check(sink.Last.Statistics is { Bins: [0,0,0,0,1] }, "Latency histogram");
        result = await Storage.ScanRanges(unit, true, (_, _, _) => throw new TimeoutException(), sink, default);
        Check(result.Success == false && sink.Last.Bytes == 0, "Timeout");
        using var cts = new CancellationTokenSource();
        try
        {
            await Storage.ScanRanges(unit * 3, true, (_, count, _) =>
            {
                cts.Cancel();
                return ValueTask.FromResult(count);
            }, sink, cts.Token);
            throw new InvalidOperationException("Cancellation ignored");
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            Check(sink.Last.Bytes == unit && sink.Last.Map[1] == Block.Pending, "Cancelled after first read");
        }
        var unavailable = new Device(Kind.Disk, "USB", "", Verdict.Unknown, "");
        result = await Storage.ScanAsync(unavailable, false, sink, default);
        Check(result.Success == null, "Unavailable disk");
        offsets.Clear();
        result = await Storage.MeasureReads(capacity, 4096, Read, sink, default);
        Check(result.Success == true && sink.Last.Bytes == sink.Last.Total && offsets.Count == 160 &&
            offsets.Take(32).SequenceEqual(Enumerable.Range(0,32).Select(n => n * (long)unit)) &&
            offsets.Skip(32).All(offset => offset % 4096 == 0 && offset >= 0 && offset <= capacity - 4096) &&
            sink.Last.Benchmark is { Sequential.Count: 32, Random.Count: 128 }, "Sequential and random reads");
        result = await Storage.MeasureReads(capacity, 4096, (_, _, _) => throw new IOException(), sink, default);
        Check(result.Success == false && sink.Last.Bytes == 0, "Benchmark read error");
        try
        {
            await Storage.MeasureReads(capacity, 4096, Read, sink, cts.Token);
            throw new InvalidOperationException("Benchmark cancellation ignored");
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
    }
}

using System.Diagnostics;
using System.IO;

namespace FullUtilities.Modules.Diagnostics;

internal sealed record ReadStats(bool Sampled, TimeSpan Time, long LastOffset, long? FirstError, double TotalLatency,
    long Errors, long[] Bins, long[] Starts, long[] Ends, double[] Maxima);

internal sealed record ReadRate(int Count, int BlockBytes, double Seconds)
{
    internal double MiB => Count * (double)BlockBytes / Storage.Chunk / Seconds;
    internal double Iops => Count / Seconds;
    internal double Latency => Seconds * 1000 / Count;
    internal string Summary => Count == 0 || Seconds <= 0 ? "—"
        : L.F("{0:N2} MiB/с   ·   {1:N1} IOPS   ·   {2:N3} мс", MiB, Iops, Latency);
}

internal sealed record ReadBenchmark(ReadRate Sequential, ReadRate Random, int SequentialTarget, int RandomTarget);

internal static partial class Storage
{
    // One outstanding read at a time. Time only completed I/O; yield between requests to bound the duty cycle.
    internal static async Task<Outcome> MeasureReads(long length, int sector,
        Func<long,int,CancellationToken,ValueTask<int>> read, IProgress<DiskProgress> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (length < Chunk || sector <= 0 || Chunk % sector != 0)
            return new(L.T("Устройство не поддерживает выбранный размер блока."), null);
        int seqCount = (int)Math.Min(32, length / Chunk);
        const int randomCount = 128;
        int small = Math.Max(4096, sector);
        long total = seqCount * Chunk + randomCount * small;
        long bytes = 0;
        var seq = new ReadRate(0, Chunk, 0);
        var rnd = new ReadRate(0, small, 0);
        var clock = Stopwatch.StartNew();
        var refresh = Stopwatch.StartNew();
        void Report() => progress.Report(new DiskProgress(bytes, total, [])
        {
            Benchmark = new ReadBenchmark(seq, rnd, seqCount, randomCount)
        });
        Report();
        try
        {
            for (int step = 0; step < seqCount + randomCount; step++)
            {
                token.ThrowIfCancellationRequested();
                if (clock.Elapsed.TotalSeconds > 20) return new(L.T("Достигнут лимит замера (20 с). Результат неполный."), null);
                bool sequential = step < seqCount;
                long offset = sequential ? step * (long)Chunk : Random.Shared.NextInt64(length / small) * small;
                int amount = sequential ? Chunk : small;
                long start = Stopwatch.GetTimestamp();
                int actual = await read(offset, amount, token).ConfigureAwait(false);
                var elapsed = Stopwatch.GetElapsedTime(start);
                bytes += Math.Clamp(actual, 0, amount);
                if (actual != amount) throw new IOException();
                if (sequential) seq = new(seq.Count + 1, Chunk, seq.Seconds + elapsed.TotalSeconds);
                else rnd = new(rnd.Count + 1, small, rnd.Seconds + elapsed.TotalSeconds);
                if (refresh.ElapsedMilliseconds >= 125 || step == seqCount - 1)
                {
                    Report();
                    refresh.Restart();
                }
                int wait = (sequential ? 32 : 4) - (int)elapsed.TotalMilliseconds;
                if (wait > 0) await Task.Delay(wait, token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            return new(L.F("Чтение Q1T1 · SEQ 1 MiB — {0}\nRND {1} KiB — {2}", seq.Summary, small / 1024, rnd.Summary), true);
        }
        catch (TimeoutException) { return new(L.T("Истекло время ожидания чтения (12 с)."), false); }
        catch (IOException) { return new(L.T("Ошибка чтения. Замер остановлен, результат неполный."), false); }
        finally { Report(); }
    }
}

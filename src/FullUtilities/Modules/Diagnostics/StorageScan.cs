using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace FullUtilities.Modules.Diagnostics;

internal static partial class Storage
{
    internal const int Chunk = 1024 * 1024;
    private const int Cells = 96;
    private static readonly SemaphoreSlim ReadSlot = new(1);

    public static Task<Outcome> ScanAsync(Device device, bool full, IProgress<DiskProgress> progress, CancellationToken token) =>
        ReadDevice(device, full, false, progress, token);

    public static Task<Outcome> BenchmarkAsync(Device device, IProgress<DiskProgress> progress, CancellationToken token) =>
        ReadDevice(device, false, true, progress, token);

    private static async Task<Outcome> ReadDevice(Device device, bool full, bool benchmark,
        IProgress<DiskProgress> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (device.Handle is not Disk disk || disk.Offline || disk.Length <= 0 ||
            disk.Sector is < 512 or > 65536 || Chunk % disk.Sector != 0 || disk.Length % disk.Sector != 0)
            return new(L.T("Чтение недоступно. Проверьте права, размер сектора и подключение."), null);

        await ReadSlot.WaitAsync(token).ConfigureAwait(false);
        try
        {
            // Validate on every run: the OS can reuse PhysicalDrive numbers after a hot swap.
            using var check = StorageNative.Open(disk.Path, true);
            if (check.IsInvalid) return new(L.T("Нет доступа к физическому диску. Проверьте права."), null);
            if (StorageNative.Length(check) != disk.Length || StorageNative.Descriptor(check) != disk.Id)
                return new(L.T("Устройство изменилось или отключено. Обновите список."), null);

            using var source = File.OpenHandle(disk.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, FileOptions.Asynchronous);
            // Raw device I/O can require a sector-aligned address, length and offset.
            var buffer = GC.AllocateArray<byte>(Chunk + 65535, pinned: true);
            int start = (int)(-Marshal.UnsafeAddrOfPinnedArrayElement(buffer, 0) & 65535);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            async ValueTask<int> Read(long offset, int count, CancellationToken ct)
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(12));
                try
                {
                    return await RandomAccess.ReadAsync(source, buffer.AsMemory(start, count), offset, deadline.Token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new TimeoutException();
                }
                finally { deadline.CancelAfter(Timeout.Infinite); }
            }
            return benchmark
                ? await MeasureReads(disk.Length, disk.Sector, Read, progress, token).ConfigureAwait(false)
                : await ScanRanges(disk.Length, full, Read, progress, token).ConfigureAwait(false);
        }
        catch (UnauthorizedAccessException) { return new(L.T("Нет доступа к физическому диску. Проверьте права."), null); }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException)
        {
            return new(L.F("Не удалось открыть устройство для чтения (0x{0:X8}).", ex.HResult), null);
        }
        finally { ReadSlot.Release(); }
    }

    // Both the empty preview and the scanner use exactly these ranges. Ends are exclusive.
    internal static DiskProgress ReadPlan(long length, bool full)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        long chunks = 1 + (length - 1) / Chunk;
        bool sample = !full && chunks > Cells;
        long steps = sample ? Cells : chunks;
        long total = sample ? Cells * Chunk : length;
        Block[] map = new Block[Math.Min(full ? 512 : Cells, steps)];
        long[] starts = new long[map.Length], ends = new long[map.Length];
        for (int i = 0; i < map.Length; i++)
        {
            long first = (i * steps + map.Length - 1) / map.Length;
            long next = ((i + 1) * steps + map.Length - 1) / map.Length;
            starts[i] = sample
                ? i == Cells - 1 ? length - Chunk : i * (chunks - 1) / (Cells - 1) * Chunk
                : first * Chunk;
            ends[i] = sample ? starts[i] + Chunk : next == steps ? length : next * Chunk;
        }
        return new DiskProgress(0,total,map)
        {
            Statistics = new ReadStats(sample, TimeSpan.Zero, 0, null, 0, 0, new long[5], starts, ends, new double[map.Length])
        };
    }

    internal static async Task<Outcome> ScanRanges(long length, bool full,
        Func<long, int, CancellationToken, ValueTask<int>> read, IProgress<DiskProgress> progress, CancellationToken token)
    {
        var plan = ReadPlan(length,full);
        var layout = plan.Statistics!;
        Block[] map = plan.Map;
        long total = plan.Total;
        long steps = 1 + (total - 1) / Chunk;
        long bytes = 0, failed = 0, slow = 0;
        int consecutive = 0;
        string? reason = null;
        var clock = Stopwatch.StartNew();
        long[] bins = new long[5];
        double[] maximums = new double[map.Length];
        double totalLatency = 0;
        long lastOffset = 0;
        long? firstError = null;
        void Report() => progress.Report(new DiskProgress(bytes, total, (Block[])map.Clone())
        {
            Statistics = new ReadStats(layout.Sampled, clock.Elapsed, lastOffset, firstError, totalLatency,
                failed, [.. bins], layout.Starts, layout.Ends, [.. maximums])
        });
        var refresh = Stopwatch.StartNew();
        Report();

        for (long step = 0; step < steps; step++)
        {
            token.ThrowIfCancellationRequested();
            long offset = layout.Sampled ? layout.Starts[step] : step * Chunk;
            int request = (int)Math.Min(Chunk, length - offset);
            int cell = (int)(step * map.Length / steps);
            int count = 0;
            long started = Stopwatch.GetTimestamp();
            try { count = await read(offset, request, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { Report(); throw; }
            catch (IOException ex)
            {
                if ((ex.HResult & 0xFFFF) is 5 or 21 or 87 or 1167)
                    reason = L.F("Доступ к устройству потерян или чтение не поддерживается (0x{0:X8}).", ex.HResult);
            }
            catch (TimeoutException) { reason = L.T("Истекло время ожидания чтения (12 с)."); }
            TimeSpan elapsed = Stopwatch.GetElapsedTime(started);
            lastOffset = offset;
            maximums[cell] = Math.Max(maximums[cell], elapsed.TotalMilliseconds);
            bytes += Math.Clamp(count, 0, request);
            if (count != request)
            {
                firstError ??= offset;
                failed++;
                map[cell] = Block.Error;
                if (++consecutive == 3) reason ??= L.T("Три ошибки чтения подряд. Проверка остановлена.");
            }
            else
            {
                totalLatency += elapsed.TotalMilliseconds;
                bins[elapsed.TotalMilliseconds switch { < 5 => 0, < 20 => 1, < 50 => 2, < 250 => 3, _ => 4 }]++;
                consecutive = 0;
                if (elapsed.TotalMilliseconds >= 250)
                {
                    slow++;
                    if (map[cell] != Block.Error) map[cell] = Block.Slow;
                }
                // A full-scan cell can span many chunks. Mark it read only when complete.
                bool complete = (step + 1) * map.Length / steps != cell;
                if (complete && map[cell] == Block.Pending) map[cell] = Block.Read;
            }
            if (reason != null) break;
            if (token.IsCancellationRequested || refresh.ElapsedMilliseconds >= 120 || step == steps - 1)
            {
                Report();
                refresh.Restart();
            }
            token.ThrowIfCancellationRequested();
            // At most one outstanding request; never compensate for a slow read with a burst.
            int wait = 32 - (int)elapsed.TotalMilliseconds;
            if (wait > 0 && step < steps - 1)
            {
                try { await Task.Delay(wait, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { Report(); throw; }
            }
        }
        Report();
        token.ThrowIfCancellationRequested();
        string result = L.F("{0} · прочитано {1:N2} из {2:N2} МиБ · ошибок {3} · медленных запросов {4}.",
            full ? L.T("Полное чтение") : L.T("Выборочное чтение"), bytes / (double)Chunk, total / (double)Chunk, failed, slow);
        if (slow > 0 || failed > 0) result += " " + L.T("Задержка или ошибка ввода-вывода сама по себе не доказывает дефект блока.");
        return new(reason == null ? result : reason + " " + result, failed == 0 && bytes == total);
    }
}

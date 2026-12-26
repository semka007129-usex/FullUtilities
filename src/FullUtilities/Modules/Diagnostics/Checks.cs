namespace FullUtilities.Modules.Diagnostics;

internal enum Mode { Quick, Full, Stress, Benchmark, ExtendedMemory, CpuBenchmark, Screen }

internal sealed class Report(Device device)
{
    internal Device Device { get; } = device;
    internal Outcome? Result;
    internal DiskProgress? Disk;
    internal DiskProgress? Speed;
    internal double Fraction;
    internal Mode LastMode;
    internal DateTime? Finished;
    internal readonly List<string> Runs = [];
    internal readonly Queue<Sample> History = [];
    internal void Record(Sample value)
    {
        if (History.Count >= 120) History.Dequeue();
        History.Enqueue(value);
    }
}

internal static class Checks
{
    // One disk read at a time (Storage), at most two work items overall.
    internal static async Task Run(IEnumerable<Report> reports, Func<Report, CancellationToken, Task<Outcome>> work,
        Action<Report> changed, CancellationToken token)
    {
        using var limit = new SemaphoreSlim(2);
        async Task RunOne(Report report)
        {
            try
            {
                await limit.WaitAsync(token);
                try
                {
                    token.ThrowIfCancellationRequested();
                    report.Result = new(L.T("Выполняется…"), null);
                    changed(report);
                    report.Result = await work(report, token);
                }
                finally { limit.Release(); }
            }
            catch (OperationCanceledException) { report.Result = new(L.T("Отменено"), null); }
            catch (Exception ex) { report.Result = new(L.F("Проверка недоступна ({0}).", ex.GetType().Name), null); }
            changed(report);
        }
        await Task.WhenAll(reports.Select(RunOne));
    }

    internal static Task<Outcome> Test(Device device, Mode mode, int seconds, int percent,
        IProgress<DiskProgress> disk, IProgress<double> ram, IProgress<Sample> sensor, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.Run(async () =>
        {
            token.ThrowIfCancellationRequested();
            if (mode == Mode.Stress && device.Kind is Kind.Cpu or Kind.Gpu)
                return await Compute.StressAsync(device, seconds, percent, sensor, token);
            switch (device.Kind)
            {
                case Kind.Disk when mode == Mode.Benchmark: return await Storage.BenchmarkAsync(device, disk, token);
                case Kind.Cpu when mode == Mode.CpuBenchmark: return await CpuTrial.Run(device, sensor, token);
                case Kind.Disk: return await Storage.ScanAsync(device, mode == Mode.Full, disk, token);
                case Kind.Memory: return Ram.Check(ram, token, extended: mode == Mode.ExtendedMemory);
                case Kind.Monitor: return Displays.Check(device);
                case Kind.Cpu:
                case Kind.Gpu:
                    var samples = new List<Sample>();
                    for (int i = 0; i < 3; i++)
                    {
                        if (i != 0) await Task.Delay(1000, token);
                        var sample = Compute.Measure(device);
                        samples.Add(sample);
                        sensor.Report(sample);
                    }
                    int count = samples.Count(x => x.Load != null || x.MHz != null || x.Celsius != null);
                    return count == 0 ? new Outcome(L.T("Телеметрия недоступна."), null)
                        : new Outcome(L.F("Получено замеров под текущей нагрузкой — {0} из 3. Стабильность не проверялась.", count),
                            count == 3 ? true : null);
                default: throw new ArgumentOutOfRangeException(nameof(device));
            }
        }, token);
    }
}

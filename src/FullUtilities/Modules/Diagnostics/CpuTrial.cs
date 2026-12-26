using System.Diagnostics;

namespace FullUtilities.Modules.Diagnostics;

// Same deterministic arithmetic and thermal watchdog in both passes.
// Short duty-limited samples are intended for local comparisons only.
internal static class CpuTrial
{
    internal static async Task<Outcome> Run(Device device, IProgress<Sample> progress, CancellationToken token)
    {
        if (device.Kind != Kind.Cpu || device.Handle is not true)
            return new(L.T("Нет однозначной привязки нагрузки и датчика к устройству."),null);
        int workers = Math.Min(4,Environment.ProcessorCount);
        if (workers < 2) return new(L.T("Для сравнения нужны два логических процессора."), null);
        var results = new List<double>();
        foreach (int count in new[] {1,workers})
        {
            long steps = 0;
            double seconds = 0;
            void Pulse(CancellationToken ct)
            {
                var begin = Stopwatch.GetTimestamp();
                long pulseSteps = 0;
                Parallel.For(0,count,new ParallelOptions { CancellationToken=ct, MaxDegreeOfParallelism=count }, i =>
                {
                    long completed = 0;
                    while (Stopwatch.GetElapsedTime(begin).TotalMilliseconds < 12)
                    {
                        ct.ThrowIfCancellationRequested();
                        double total = 0;
                        for (int j=1;j<=2048;j++)
                        {
                            double value = Math.Sqrt(j);
                            total += value*value;
                        }
                        if (!double.IsFinite(total) || Math.Abs(total-2098176)>0.0001) throw new ArithmeticException();
                        completed += 2048;
                    }
                    Interlocked.Add(ref pulseSteps,completed);
                });
                steps += pulseSteps;
                seconds += Stopwatch.GetElapsedTime(begin).TotalSeconds;
            }
            var outcome = await Compute.GuardedAsync(TimeSpan.FromSeconds(4), () => Compute.Measure(device),
                () => {}, Pulse, progress, token);
            if (outcome.Success != true) return outcome;
            if (steps==0 || seconds < 0.05) return new(L.T("Недостаточно замеров для сравнения."),null);
            results.Add(steps/seconds/1e6);
        }
        return new(L.F("√x · млн вычислений за секунду активной работы\n1 поток — {0:N1}   ·   потоков {1} — {2:N1}   ·   ускорение ×{3:N2}",
            results[0],workers,results[1],results[1]/results[0]),true);
    }
}

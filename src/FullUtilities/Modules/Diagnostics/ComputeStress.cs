using System.Diagnostics;

namespace FullUtilities.Modules.Diagnostics;

internal static partial class Compute
{
    private static readonly SemaphoreSlim StressSlot = new(1, 1);

    internal static async Task<Outcome> StressAsync(Device device, int seconds, int percent,
        IProgress<Sample> progress, CancellationToken token)
    {
        if (seconds is not (10 or 20 or 30) || percent is not (5 or 10 or 15))
            return new(L.T("Неподдерживаемый режим нагрузки."), null);
        if (device.Kind == Kind.Cpu && device.Handle is not true ||
            device.Kind == Kind.Gpu && device.Handle is not ComputeGraphics.Adapter { Single: true } ||
            device.Kind is not (Kind.Cpu or Kind.Gpu))
            return new(L.T("Нет однозначной привязки нагрузки и датчика к устройству."), null);
        if (!StressSlot.Wait(0)) return new(L.T("Другой тест нагрузки уже выполняется."), null);
        ComputeGraphics.Work? gpu = null;
        try
        {
            void Prepare()
            {
                if (device.Handle is ComputeGraphics.Adapter adapter) gpu = new(adapter);
            }

            void Pulse(CancellationToken ct)
            {
                // Duty cycle of a single worker, not a target for total utilization.
                var start = Stopwatch.GetTimestamp();
                while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < percent)
                {
                    ct.ThrowIfCancellationRequested();
                    if (gpu != null) gpu.Step();
                    else CpuStep();
                }
            }

            return await GuardedAsync(TimeSpan.FromSeconds(seconds), () => Measure(device),
                Prepare, Pulse, progress, token).ConfigureAwait(false);
        }
        finally
        {
            try { gpu?.Dispose(); }
            finally { StressSlot.Release(); }
        }
    }

    private static void CpuStep()
    {
        double sum = 0;
        for (int i = 1; i <= 4096; i++)
        {
            var root = Math.Sqrt(i);
            sum += root * root;
        }
        if (!double.IsFinite(sum) || Math.Abs(sum - 8390656) > 0.0001)
            throw new ArithmeticException();
    }

    // No work runs while polling. A missing, implausible or late sensor reading
    // stops the session. Repeat the check after potentially slow D3D initialization.
    internal static async Task<Outcome> GuardedAsync(TimeSpan duration, Func<Sample> measure, Action prepare,
        Action<CancellationToken> pulse, IProgress<Sample> progress, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(duration);
        var ct = limit.Token;
        bool started = false, prepared = false;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                long requested = Stopwatch.GetTimestamp();
                var sample = await Task.Run(measure, ct).WaitAsync(TimeSpan.FromMilliseconds(1500), ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                progress.Report(sample);
                if (sample.Celsius is not (>= 5 and <= 150))
                    return new(L.T("Остановка. Нет достоверной температуры устройства."), null);
                if (sample.Celsius >= 75)
                    return new(L.F("Автоостановка при {0:N1} °C. Предел 75 °C.", sample.Celsius), false);
                if (!prepared)
                {
                    prepare();
                    prepared = true;
                    continue;
                }

                for (int i = 0; i < 5; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    if (Stopwatch.GetElapsedTime(requested).TotalMilliseconds > 1500) throw new TimeoutException();
                    var start = Stopwatch.GetTimestamp();
                    pulse(ct);
                    started = true;
                    var rest = TimeSpan.FromMilliseconds(100) - Stopwatch.GetElapsedTime(start);
                    if (rest <= TimeSpan.Zero) return new(L.T("Остановка. Устройство отвечает слишком медленно."), null);
                    await Task.Delay(rest, ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return new(L.T("Остановлено пользователем."), null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return started
                ? new(L.T("Заданный интервал завершён. Во время нагрузки ошибок не зарегистрировано."), true)
                : new(L.T("Истекло время ожидания запуска нагрузки."), null);
        }
        catch (TimeoutException)
        {
            return new(L.T("Остановка. Датчик не ответил вовремя."), null);
        }
        catch (Exception ex)
        {
            return new(L.F("Сбой нагрузки или устройства ({0}).", ex.GetType().Name), false);
        }
    }
}

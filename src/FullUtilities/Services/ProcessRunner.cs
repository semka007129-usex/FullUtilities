using System.Diagnostics;
using System.IO;
using System.Text;

namespace FullUtilities.Services;

public sealed record ProcessResult(int ExitCode, string Output, string Error);

/// <summary>Запуск внешних процессов.</summary>
public static class ProcessRunner
{
    /// <summary>Запускает консольную программу без окна и возвращает её вывод.</summary>
    public static async Task<ProcessResult?> CaptureAsync(string file, IEnumerable<string> args,
        TimeSpan? timeout = null, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["NO_COLOR"] = "1";
        psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout ?? TimeSpan.FromMinutes(2));
        try
        {
            using var p = Process.Start(psi);
            if (p is null) return null;
            var outTask = p.StandardOutput.ReadToEndAsync(cts.Token);
            var errTask = p.StandardError.ReadToEndAsync(cts.Token);
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                throw;
            }
            return new ProcessResult(p.ExitCode, await outTask, await errTask);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; } // таймаут
        catch (System.ComponentModel.Win32Exception) { return null; }                          // программа не найдена
    }

    /// <summary>
    /// Запускает программу (например деинсталлятор) и ждёт завершения её самой и всех
    /// порождённых ею процессов. Отмена <paramref name="ct"/> прекращает ожидание, но не убивает процесс.
    /// </summary>
    public static async Task<int?> RunAndWaitTreeAsync(string file, string arguments, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(file, arguments) { UseShellExecute = false };
        var dir = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) psi.WorkingDirectory = dir;

        var job = Native.CreateJobObject(IntPtr.Zero, null);
        try
        {
            using var p = Process.Start(psi) ?? throw new InvalidOperationException(L.T("Процесс не запущен"));
            var inJob = job != IntPtr.Zero && Native.AssignProcessToJobObject(job, p.Handle);

            await p.WaitForExitAsync(ct);
            var code = p.ExitCode;

            if (inJob)
            {
                // Многие деинсталляторы копируют себя во временную папку и перезапускаются — ждём их.
                while (!ct.IsCancellationRequested)
                {
                    if (!Native.QueryInformationJobObject(job, Native.JobObjectBasicAccountingInformation,
                            out var info, System.Runtime.InteropServices.Marshal.SizeOf<Native.JOBOBJECT_BASIC_ACCOUNTING_INFORMATION>(), IntPtr.Zero))
                        break;
                    if (info.ActiveProcesses == 0) break;
                    await Task.Delay(500, ct);
                }
            }
            return code;
        }
        catch (OperationCanceledException) { return null; }
        finally
        {
            if (job != IntPtr.Zero) Native.CloseHandle(job);
        }
    }

    /// <summary>
    /// Запускает консольную утилиту и передаёт её вывод построчно. Строки, обновляемые
    /// через возврат каретки (прогресс «34%»), передаются с флагом progress = true.
    /// Отмена завершает утилиту. Возвращает код выхода или null.
    /// </summary>
    public static async Task<int?> StreamAsync(string file, string arguments, Encoding encoding,
        Action<string, bool> onLine, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(file, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
        };
        using var p = Process.Start(psi);
        if (p is null) return null;

        async Task Pump(StreamReader reader)
        {
            var buffer = new char[2048];
            var line = new StringBuilder();
            int n;
            while ((n = await reader.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                for (var i = 0; i < n; i++)
                {
                    var c = buffer[i];
                    if (c is '\r' or '\n')
                    {
                        var text = line.ToString().Replace("\0", "").Trim();
                        line.Clear();
                        if (text.Length > 0) onLine(text, c == '\r' && (i + 1 >= n || buffer[i + 1] != '\n'));
                        if (c == '\r' && i + 1 < n && buffer[i + 1] == '\n') i++;
                    }
                    else line.Append(c);
                }
            }
            var rest = line.ToString().Replace("\0", "").Trim();
            if (rest.Length > 0) onLine(rest, false);
        }

        var outTask = Pump(p.StandardOutput);
        var errTask = Pump(p.StandardError);
        try { await p.WaitForExitAsync(ct); }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            return null;
        }
        await Task.WhenAll(outTask, errTask);
        return p.ExitCode;
    }

    /// <summary>ANSI-кодировка системы (так пишет chkdsk при перенаправлении вывода).</summary>
    public static Encoding AnsiEncoding
    {
        get
        {
            try { return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage); }
            catch { return Encoding.UTF8; }
        }
    }

    /// <summary>OEM-кодировка консоли (вывод DISM, ipconfig).</summary>
    public static Encoding OemEncoding
    {
        get
        {
            try { return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
            catch { return Encoding.UTF8; }
        }
    }

    /// <summary>Ищет исполняемый файл в PATH (аналог where.exe).</summary>
    public static string? FindInPath(string exe)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var full = Path.Combine(Environment.ExpandEnvironmentVariables(dir), exe);
                if (File.Exists(full)) return full;
            }
            catch { /* некорректный элемент PATH */ }
        }
        return null;
    }
}

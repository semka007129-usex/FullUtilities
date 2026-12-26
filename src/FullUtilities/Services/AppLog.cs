using System.Globalization;
using System.IO;
using System.Text;

namespace FullUtilities.Services;

public enum LogLevel { Info, Warning, Error }

public sealed record LogRecord(DateTime Time, LogLevel Level, string Source, string Event, string Message);

/// <summary>
/// Журнал работы программы (%LocalAppData%\FullUtilities\logs\fullutilities-ГГГГ-ММ.log).
/// Пишут все процессы: окно (app), активная защита (agent) и фоновая проверка (scan).
/// Формат строки: время ⇥ уровень ⇥ источник ⇥ событие ⇥ сообщение.
/// Код события (например «scan.done») не зависит от языка и используется для статистики.
/// </summary>
public static class AppLog
{
    private static readonly object Sync = new();

    public static string Dir { get; } = Path.Combine(AppSettings.DataDir, "logs");

    /// <summary>Источник записей текущего процесса: app, agent или scan.</summary>
    public static string Source { get; set; } = "app";

    private static string CurrentFile => Path.Combine(Dir, $"fullutilities-{DateTime.Now:yyyy-MM}.log");

    public static void Info(string evt, string message) => Write(LogLevel.Info, evt, message);
    public static void Warn(string evt, string message) => Write(LogLevel.Warning, evt, message);

    public static void Error(string evt, string message, Exception? ex = null) =>
        Write(LogLevel.Error, evt, ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}");

    public static void Write(LogLevel level, string evt, string message)
    {
        var line = string.Join('\t',
            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            level, Source, evt,
            message.Replace("\r", " ").Replace("\n", " ⏎ ").Replace("\t", " ")) + Environment.NewLine;

        lock (Sync)
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    Directory.CreateDirectory(Dir);
                    using var fs = new FileStream(CurrentFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    var bytes = Encoding.UTF8.GetBytes(line);
                    fs.Write(bytes, 0, bytes.Length);
                    return;
                }
                catch (IOException) { Thread.Sleep(15); }
                catch { return; }
            }
        }
    }

    /// <summary>Последние записи (новые — первыми) из файлов за несколько месяцев.</summary>
    public static List<LogRecord> ReadRecent(int max = 5000)
    {
        var result = new List<LogRecord>();
        if (!Directory.Exists(Dir)) return result;
        foreach (var file in Directory.GetFiles(Dir, "fullutilities-*.log").OrderByDescending(f => f))
        {
            string[] lines;
            try
            {
                using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs, Encoding.UTF8);
                lines = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            }
            catch { continue; }

            for (var i = lines.Length - 1; i >= 0; i--)
            {
                var p = lines[i].TrimEnd('\r').Split('\t');
                if (p.Length < 5) continue;
                if (!DateTime.TryParseExact(p[0], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) continue;
                Enum.TryParse<LogLevel>(p[1], out var level);
                result.Add(new LogRecord(t, level, p[2], p[3], string.Join(' ', p.Skip(4))));
                if (result.Count >= max) return result;
            }
        }
        return result;
    }

    /// <summary>Размер всех файлов журнала — для быстрой проверки изменений.</summary>
    public static long TotalSize()
    {
        try { return Directory.Exists(Dir) ? Directory.GetFiles(Dir, "*.log").Sum(f => new FileInfo(f).Length) : 0; }
        catch { return 0; }
    }

    /// <summary>Удаляет журналы старше полугода.</summary>
    public static void Prune()
    {
        try
        {
            if (!Directory.Exists(Dir)) return;
            foreach (var f in Directory.GetFiles(Dir, "fullutilities-*.log"))
                if (File.GetLastWriteTime(f) < DateTime.Now.AddMonths(-6)) File.Delete(f);
        }
        catch { }
    }

    public static void Clear()
    {
        lock (Sync)
        {
            try
            {
                foreach (var f in Directory.GetFiles(Dir, "fullutilities-*.log")) File.Delete(f);
            }
            catch { }
        }
    }
}

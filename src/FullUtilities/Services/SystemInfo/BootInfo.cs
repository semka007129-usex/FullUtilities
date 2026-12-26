using System.Diagnostics.Eventing.Reader;

namespace FullUtilities.Services.SystemInfo;

/// <summary>
/// Время включения ПК. При «быстром запуске» Windows (включён по умолчанию) выключение — это гибернация ядра,
/// поэтому LastBootUpTime и TickCount не сбрасываются и показывают загрузку недельной давности.
/// Событие Kernel-Boot 27 пишется при каждом включении — и обычном, и быстром, — по нему и считаем.
/// </summary>
public static class BootInfo
{
    private static DateTime _cachedAt;
    private static DateTime _powerOn;
    private static DateTime? _wake;

    /// <summary>Последнее включение ПК (кэшируется на минуту).</summary>
    public static DateTime PowerOnTime
    {
        get { Refresh(); return _powerOn; }
    }

    /// <summary>Последний выход из спящего режима после включения (или null).</summary>
    public static DateTime? LastWake
    {
        get { Refresh(); return _wake; }
    }

    public static TimeSpan Uptime => DateTime.Now - PowerOnTime;

    /// <summary>Сбросить кэш (кнопка «Обновить»).</summary>
    public static void Invalidate() => _cachedAt = default;

    private static void Refresh()
    {
        if (DateTime.UtcNow - _cachedAt < TimeSpan.FromMinutes(1)) return;
        var fallback = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
        var powerOn = Latest("*[System[Provider[@Name='Microsoft-Windows-Kernel-Boot'] and EventID=27]]") ?? fallback;
        var wake = Latest("*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=107]]");
        _powerOn = powerOn;
        _wake = wake > powerOn ? wake : null;
        _cachedAt = DateTime.UtcNow;
    }

    private static DateTime? Latest(string xpath)
    {
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, xpath) { ReverseDirection = true });
            using var record = reader.ReadEvent();
            return record?.TimeCreated;
        }
        catch { return null; }
    }
}

using System.Buffers.Binary;
using System.Text.Json;
using FullUtilities.Services.Security;

namespace FullUtilities.Modules.Diagnostics;

internal static partial class Storage
{
    internal sealed record Passport((string Label, string Value)[] Fields, string Status, string Temperature,
        string Hours, string Wear, string TableSource, SmartRow[] Rows, bool IsNvme, bool Warning);
    internal sealed record SmartRow(string Id, string Meaning, string Raw, string Current = "—",
        string Worst = "—", string Threshold = "—", bool Warning = false);

    internal static Passport BuildPassport(JsonElement row, string path, StorageNative.Identity? id, string media,
        string bus, string status, long length, byte[] health, byte[] response)
    {
        static string Value(string? s) => string.IsNullOrWhiteSpace(s) ? "—" : s.Trim();
        static string Bytes(long n) => n > 0 ? n.ToString("N0", L.Culture) : "—";
        string serial = Value(id?.Serial);
        if (serial == "—") serial = Value(row.Str("serial"));

        (string, string)[] fields =
        [
            (L.T("Устройство"), path),
            (L.T("Буквы томов"), Value(row.Str("letters"))),
            (L.T("Носитель / шина"), $"{media}   /   {bus}"),
            (L.T("Серийный номер"), serial),
            (L.T("Версия прошивки"), Value(row.Str("fw"))),
            (L.T("Разделы / разметка"), $"{Number(row, "partitions")?.ToString() ?? "—"}   /   {Value(row.Str("style"))}"),
            (L.T("Логический / физический сектор, Б"), $"{Bytes(row.Int("sector"))}   /   {Bytes(row.Int("physicalSector"))}"),
            (L.T("Заявлено, байт · Get-Disk"), Bytes(row.Long("size"))),
            (L.T("Длина, байт · IOCTL"), Bytes(length)),
            (L.T("Геометрия WMI, ГиБ ≈"), Size(row.Long("geometry"))),
            ("Windows PnP", Value(row.Str("pnp"))),
            (L.T("Неисправленные ошибки · чтение / запись"),
                $"{Number(row,"read")?.ToString() ?? "—"}   /   {Number(row,"write")?.ToString() ?? "—"}")
        ];

        string temp = Number(row, "temp") is > 0 and < 150 ? $"{row.Int("temp")} °C" : "—";
        string hours = Number(row, "hours")?.ToString("N0", L.Culture) ?? "—";
        string wear = Number(row, "wear") is long w ? $"{w} %" : "—";
        bool warning = Number(row, "status") is 1 or 2 || row.Long("read") > 0 || row.Long("write") > 0;
        if (row.Long("size") > 0 && length > 0 && row.Long("size") != length)
        {
            warning = true;
            status += "   ·   " + L.T("Размеры Get-Disk и IOCTL различаются. Проверьте конфигурацию устройства.");
        }
        if (ParseNvme(health) != null)
        {
            var rows = NvmeRows(health);
            return new(fields, status, rows[1].Raw, rows[11].Raw, rows[4].Raw, "NVMe SMART / Health",
                rows, true, warning || rows.Any(r => r.Warning));
        }

        static byte[] ReadData(string? text)
        {
            if (string.IsNullOrEmpty(text)) return [];
            var bytes = new byte[512];
            return Convert.TryFromBase64String(text, bytes, out int n) && n == 512 ? bytes : [];
        }
        byte[] thresholds = ReadData(row.Str("thresholds"));
        string source = "ATA SMART · IOCTL";
        var attributes = response.Length == 516 ? AtaRows(response[4..], thresholds) : [];
        if (attributes.Length == 0 && id?.Bus != 17)
        {
            source = "ATA SMART · WMI";
            attributes = AtaRows(ReadData(row.Str("attributes")), thresholds);
        }
        if (attributes.Any(a => a.Threshold != "—")) source += "   /   " + L.T("пороги WMI");
        if (response.Length == 516)
        {
            bool failure = BitConverter.ToUInt32(response) != 0;
            warning |= failure;
            status += "   ·   " + (failure ? L.T("SMART · прогнозируется отказ") : L.T("SMART · устройство не прогнозирует отказ"));
        }
        return new(fields, status, temp, hours, wear, source, attributes, false, warning || attributes.Any(a => a.Warning));
    }

    private static bool ValidPage(byte[] page) =>
        page.Length == 512 && page[0] != 255 && page.Sum(b => b) % 256 == 0;

    internal static SmartRow[] AtaRows(byte[] page, byte[] thresholds)
    {
        if (!ValidPage(page)) return [];
        var limits = new Dictionary<byte, byte>();
        if (ValidPage(thresholds))
            for (int p = 2; p < 362; p += 12)
                if (thresholds[p] is not (0 or 255)) limits[thresholds[p]] = thresholds[p + 1];

        var rows = new List<SmartRow>();
        for (int p = 2; p < 362; p += 12)
        {
            byte id = page[p];
            if (id is 0 or 255) continue;
            bool available = limits.TryGetValue(id, out byte threshold);
            ulong raw = BitConverter.ToUInt64(page, p + 5) & 0xFFFFFFFFFFFFUL;
            byte current = page[p + 3];
            rows.Add(new(id.ToString("X2"), AtaLabel(id), raw.ToString("X12"), current.ToString(),
                page[p + 4].ToString(), available ? threshold.ToString() : "—",
                available && threshold is > 0 and < 254 && current > 0 && current <= threshold));
        }
        return rows.ToArray();
    }

    private static string AtaLabel(byte id) => id switch
    {
        0x01 => L.T("Ошибки чтения"),
        0x03 => L.T("Время раскрутки"),
        0x04 => L.T("Запуски и остановки"),
        0x05 => L.T("Переназначенные секторы"),
        0x07 => L.T("Ошибки позиционирования"),
        0x09 => L.T("Наработка"),
        0x0A => L.T("Повторы раскрутки"),
        0x0C => L.T("Включения"),
        0xBB => L.T("Неисправимые ошибки"),
        0xBC => L.T("Тайм-ауты команд"),
        0xBE => L.T("Температура воздуха"),
        0xC0 => L.T("Аварийные парковки"),
        0xC1 => L.T("Циклы парковки"),
        0xC2 => L.T("Температура"),
        0xC4 => L.T("События переназначения"),
        0xC5 => L.T("Нестабильные секторы"),
        0xC6 => L.T("Неисправимые секторы"),
        0xC7 => L.T("Ошибки интерфейса CRC"),
        0xF1 => L.T("Записано LBA"),
        0xF2 => L.T("Прочитано LBA"),
        _ => L.T("Атрибут производителя")
    };

    internal static SmartRow[] NvmeRows(byte[] page)
    {
        if (ParseNvme(page) == null) return [];
        string Counter(int offset) => BinaryPrimitives.ReadUInt128LittleEndian(page.AsSpan(offset)).ToString("N0", L.Culture);
        static string Temperature(int k) => k is > 213 and < 423 ? $"{k - 273} °C" : "—";
        var rows = new List<SmartRow>
        {
            new("00", L.T("Критические предупреждения"), $"0x{page[0]:X2}", Warning: page[0] != 0),
            new("01", L.T("Температура контроллера"), Temperature(BitConverter.ToUInt16(page,1))),
            new("03", L.T("Доступный резерв"), $"{page[3]} %", Warning: page[3] < page[4]),
            new("04", L.T("Порог резерва"), $"{page[4]} %"),
            new("05", L.T("Оценка износа"), $"{page[5]} %", Warning: page[5] >= 100),
            new("20", L.T("Прочитано, ед. по 512 000 Б"), Counter(32)),
            new("30", L.T("Записано, ед. по 512 000 Б"), Counter(48)),
            new("40", L.T("Команды чтения"), Counter(64)),
            new("50", L.T("Команды записи"), Counter(80)),
            new("60", L.T("Занятость контроллера, мин"), Counter(96)),
            new("70", L.T("Включения"), Counter(112)),
            new("80", L.T("Наработка, ч"), Counter(128)),
            new("90", L.T("Аварийные отключения"), Counter(144)),
            new("A0", L.T("Ошибки носителя и данных"), Counter(160), Warning: page.AsSpan(160,16).IndexOfAnyExcept((byte)0) >= 0),
            new("B0", L.T("Записи в журнале ошибок"), Counter(176)),
            new("C0", L.T("Выше порога предупреждения, мин"), BitConverter.ToUInt32(page,192).ToString()),
            new("C4", L.T("Критическая температура, мин"), BitConverter.ToUInt32(page,196).ToString())
        };
        for (int n = 0; n < 8; n++)
        {
            int offset = 200 + n * 2;
            string temp = Temperature(BitConverter.ToUInt16(page,offset));
            if (temp != "—") rows.Add(new(offset.ToString("X2"), L.F("Датчик температуры {0}", n + 1), temp));
        }
        return rows.ToArray();
    }
}

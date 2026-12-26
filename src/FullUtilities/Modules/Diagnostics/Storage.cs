using FullUtilities.Services.Security;
using System.Buffers.Binary;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FullUtilities.Modules.Diagnostics;

internal static partial class Storage
{
    // Match physical media by unique ID/serial and size, never by order or friendly name.
    internal const string Inventory = """
        $physical = @(Get-PhysicalDisk)
        $disks = @(Get-Disk)
        $parts = @(Get-Partition -ErrorAction SilentlyContinue)
        $limits = @(Get-CimInstance -Namespace root\wmi -ClassName MSStorageDriver_FailurePredictThresholds -ErrorAction SilentlyContinue)
        $attributes = @(Get-CimInstance -Namespace root\wmi -ClassName MSStorageDriver_FailurePredictData -ErrorAction SilentlyContinue)
        function RawSmart($items, $instance) {
            if (-not $instance) { return }
            $exact = @($items | Where-Object {
                $_.InstanceName -eq $instance -or ($_.InstanceName -replace '_\d+$','') -eq $instance
            })
            if ($exact.Count -eq 1 -and $exact[0].VendorSpecific.Length -eq 512) {
                [Convert]::ToBase64String([byte[]]$exact[0].VendorSpecific)
            }
        }
        $rows = @(Get-CimInstance Win32_DiskDrive | ForEach-Object {
            $w = $_
            $d = $disks | Where-Object { $_.Number -eq $w.Index } | Select-Object -First 1
            $p = @($physical | Where-Object {
                $_.Size -eq $d.Size -and (($d.UniqueId -and $_.UniqueId -eq $d.UniqueId) -or
                    ($d.SerialNumber -and $_.SerialNumber -eq $d.SerialNumber))
            })
            $rc = if ($d) { Get-StorageReliabilityCounter -Disk $d -ErrorAction SilentlyContinue }
            $bus = if ($d) { [string]$d.BusType } else { $w.InterfaceType }
            $media = $null
            if ($p.Count -eq 1) { $media = [string]$p[0].MediaType }
            $status = $null
            switch ([string]$d.HealthStatus) {
                'Healthy' { $status = 0 }
                'Warning' { $status = 1 }
                'Unhealthy' { $status = 2 }
                default {
                    if ($d.CimInstanceProperties -and $null -ne $d.CimInstanceProperties['HealthStatus'].Value) {
                        $status = [int]$d.CimInstanceProperties['HealthStatus'].Value
                    }
                }
            }
            $sector = if ($d.LogicalSectorSize) { $d.LogicalSectorSize } else { $w.BytesPerSector }
            $letters = @($parts | Where-Object { $_.DiskNumber -eq $w.Index -and $_.DriveLetter -match '^[A-Za-z]$' } |
                ForEach-Object { [string]$_.DriveLetter + ':' } | Sort-Object -Unique)
            [ordered]@{
                index = $w.Index; model = $w.Model; fw = $w.FirmwareRevision
                letters = $letters -join '  '; serial = ([string]$w.SerialNumber).Trim()
                physicalSector = $d.PhysicalSectorSize; partitions = $w.Partitions; style = [string]$d.PartitionStyle
                pnp = $w.PNPDeviceID
                thresholds = RawSmart $limits $w.PNPDeviceID
                attributes = RawSmart $attributes $w.PNPDeviceID
                bus = $bus; media = $media; status = $status
                size = $d.Size; geometry = $w.Size; offline = $d.IsOffline
                sector = $sector
                temp = $rc.Temperature; hours = $rc.PowerOnHours; wear = $rc.Wear
                read = $rc.ReadErrorsUncorrected; write = $rc.WriteErrorsUncorrected
            }
        })
        ConvertTo-Json -InputObject $rows -Compress
        """;

    internal sealed record Disk(string Path, StorageNative.Identity? Id, long Length, int Sector, bool Offline,
        Passport Info);

    public static Device[] Discover()
    {
        var rows = PowerShellRunner.RunJsonAsync(Inventory, TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
        return rows.AsArray().Where(row => Number(row, "index") is >= 0 and <= int.MaxValue)
            .Select(Describe).ToArray();
    }

    private static long? Number(JsonElement row, string key) =>
        row.TryGetProperty(key, out var item) && item.ValueKind == JsonValueKind.Number &&
        item.TryGetInt64(out long value) && value >= 0 ? value : null;

    private static Device Describe(JsonElement row)
    {
        int index = row.Int("index");
        string path = @"\\.\PhysicalDrive" + index;
        using var read = StorageNative.Open(path, true);
        using var limited = read.IsInvalid ? StorageNative.Open(path, false) : null;
        var h = limited ?? read;
        var id = StorageNative.Descriptor(h);
        long length = StorageNative.Length(h);
        string windows = row.Str("model")?.Trim() ?? "";
        bool nvme = id?.Bus == 17;
        bool ata = id?.Bus is 3 or 11;
        string model = nvme || ata ? StorageNative.Model(h, nvme) : "";
        string bus = row.Str("bus") ?? "—";
        string media = row.Str("media") is "HDD" or "SSD" or "SCM" ? row.Str("media")! : "—";
        bool offline = row.Bool("offline") == true;
        var fields = new List<string>
        {
            L.F("Тип {0} · шина {1} · прошивка {2}", media, bus, row.Str("fw") ?? "—"),
            L.F("Заявлено, ГиБ · Get-Disk {0} · IOCTL {1} · геометрия WMI ≈ {2}",
                Size(row.Long("size")), Size(length), Size(row.Long("geometry"))),
            L.T("Чтение не подтверждает физическую ёмкость. Геометрия WMI округляется.")
        };
        if (row.Long("size") > 0 && length > 0 && row.Long("size") != length)
            fields.Add(L.T("Размеры Get-Disk и IOCTL различаются. Проверьте конфигурацию устройства."));
        string status = Number(row, "status") switch
        {
            0 => L.T("исправен по данным Windows"),
            1 => L.T("предупреждение Windows"),
            2 => L.T("Windows сообщает о проблеме"),
            _ => "—"
        };
        fields.Add("Windows HealthStatus · " + status);
        byte[] health = nvme ? StorageNative.NvmeHealth(h) : [];
        byte[] smart = ata ? StorageNative.Smart(h) : [];
        var info = BuildPassport(row, path, id, media, bus, status, length, health, smart);
        string? decoded = ParseNvme(health);
        if (decoded != null) fields.Add(decoded);
        else
        {
            if (smart.Length == 516)
                fields.Add(BitConverter.ToUInt32(smart) == 0 ? L.T("SMART · устройство не прогнозирует отказ") : L.T("SMART · прогнозируется отказ"));
            if (info.Rows.Length == 0)
                fields.Add(L.T("SMART / NVMe Health недоступны. Возможны ограничения драйвера, прав или USB-моста."));
            else fields.Add(info.TableSource);
            if (AtaCounters(smart) is { } counters) fields.Add(counters);
            var temp = Number(row, "temp");
            fields.Add(L.F("Windows Storage · {0} °C · наработка {1} ч · износ {2} %",
                temp is > 0 and < 150 ? temp.ToString() : "—", Number(row, "hours")?.ToString() ?? "—",
                Number(row, "wear")?.ToString() ?? "—"));
        }
        fields.Add(L.F("Windows Storage · неисправленные ошибки чтения {0} · записи {1}",
            Number(row, "read")?.ToString() ?? "—", Number(row, "write")?.ToString() ?? "—"));
        if (offline || length <= 0 || read.IsInvalid)
            fields.Add(L.T("Физическое чтение недоступно. Проверьте права и подключение."));
        string evidence = L.F("Модель Windows (Win32_DiskDrive) «{0}» · {1} IDENTIFY «{2}». Учитывайте OEM и ревизии.",
            windows, nvme ? "NVMe" : ata ? "ATA" : "—", model.Length > 0 ? model : "—");
        var target = new Disk(path, id, length, row.Int("sector"), offline, info);
        string letters = row.Str("letters") ?? "";
        return new Device(Kind.Disk, $"#{index}  {windows}" + (letters.Length == 0 ? "" : $"   ·   {letters}"), string.Join("\n", fields),
            CompareModels(windows, model), evidence, target) { Specs = info.Fields };
    }

    private static string Size(long bytes) => bytes > 0 ? (bytes / 1073741824d).ToString("N2", L.Culture) : "—";

    internal static string? AtaCounters(byte[] response)
    {
        // STORAGE_PREDICT_FAILURE has a 4-byte status followed by 512 vendor bytes.
        // Only expose the raw fields of checksum-valid ATA tables. IDs and units vary.
        if (response.Length != 516 || response.Skip(4).Sum(b => b) % 256 != 0) return null;
        var attributes = new List<string>();
        for (int p = 6; p < 6 + 30 * 12; p += 12)
        {
            if (response[p] is not (0x05 or 0xC5 or 0xC6)) continue;
            ulong raw = BitConverter.ToUInt64(response, p + 5) & 0xFFFFFFFFFFFFUL;
            attributes.Add($"{response[p]:X2} = {raw}");
        }
        return attributes.Count == 0 ? null
            : L.F("ATA SMART RAW · {0}. Значения зависят от производителя.", string.Join(" · ", attributes));
    }

    internal static Verdict CompareModels(string windows, string identify)
    {
        static string Normalize(string s)
        {
            string model = Regex.Replace(s.ToUpperInvariant().Trim(), @"^(ATA|NVME)\s+|\s+(?:(?:ATA|SCSI|USB)\s+)?DISK DEVICE$", "");
            return Regex.Replace(model, "[^A-Z0-9]", "");
        }
        string a = Normalize(windows), b = Normalize(identify);
        if (Math.Min(a.Length, b.Length) < 5 || !a.Any(char.IsDigit) || !b.Any(char.IsDigit)) return Verdict.Unknown;
        if (a == b) return Verdict.Match;
        // Truncated names, bridge prefixes and OEM suffixes are inconclusive.
        if (a.Contains(b) || b.Contains(a)) return Verdict.Unknown;
        return Verdict.Mismatch;
    }

    internal static string? ParseNvme(ReadOnlySpan<byte> data)
    {
        if (data.Length < 512 || data.IndexOfAnyExcept((byte)0) < 0 || data.IndexOfAnyExcept((byte)255) < 0)
            return null;
        int kelvin = BinaryPrimitives.ReadUInt16LittleEndian(data[1..]);
        string temp = kelvin is > 213 and < 423 ? (kelvin - 273).ToString() : "—";
        return L.F("NVMe SMART (контроллер) · {0} °C · наработка {1} ч · износ {2} %\nПредупреждения 0x{3:X2} · резерв {4} % (порог {5} %) · ошибки носителя {6} · аварийные отключения {7}",
            temp, BinaryPrimitives.ReadUInt128LittleEndian(data[128..]), data[5], data[0], data[3], data[4],
            BinaryPrimitives.ReadUInt128LittleEndian(data[160..]), BinaryPrimitives.ReadUInt128LittleEndian(data[144..]));
    }
}

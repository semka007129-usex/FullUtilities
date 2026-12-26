using System.Globalization;
using System.Text;
using System.Text.Json;
using FullUtilities.Services.Security;

namespace FullUtilities.Services.Hardware;

public sealed record InfoItem(string Key, string Value);

public sealed record InfoGroup(string? Title, List<InfoItem> Items);

public sealed record InfoSection(string Glyph, string Title, List<InfoGroup> Groups);

public sealed record PcSummary(string ComputerName, string Os, string Cpu, string Ram, string Gpu, string Storage, string Board);

/// <summary>
/// Сведения о компьютере (как в AIDA64). Используются только стандартные классы WMI/CIM и
/// реестр Windows, поэтому работает на любом ПК с Windows 10/11.
/// </summary>
public static class PcInfoService
{
    private const string Script = """
        function Safe($b) { try { & $b } catch { $null } }
        function D($d) { if ($d) { ([datetime]$d).ToString('o') } else { $null } }
        $os   = Get-CimInstance Win32_OperatingSystem
        $cs   = Get-CimInstance Win32_ComputerSystem
        $cv   = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
        $gpuReg = @(Safe { Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}' -ErrorAction Stop |
            ForEach-Object { $p = Get-ItemProperty $_.PSPath; [pscustomobject]@{ desc = [string]$p.DriverDesc; mem = $p.'HardwareInformation.qwMemorySize' } } })
        $nicCfg = @(Get-CimInstance Win32_NetworkAdapterConfiguration -Filter 'IPEnabled=True')
        $monParams = @(Safe { Get-CimInstance -Namespace root\wmi -ClassName WmiMonitorBasicDisplayParams -ErrorAction Stop })
        $result = [ordered]@{
          os = [ordered]@{
            caption = $os.Caption; version = $os.Version; build = $os.BuildNumber; arch = $os.OSArchitecture
            display = $cv.DisplayVersion; ubr = $cv.UBR; installed = D $os.InstallDate
            user = $env:USERNAME; computer = $env:COMPUTERNAME; locale = (Get-Culture).DisplayName; dir = $os.WindowsDirectory
            firmware = (Safe { (Get-ItemProperty 'HKLM:\System\CurrentControlSet\Control' -ErrorAction Stop).PEFirmwareType })
            secureBoot = (Safe { Confirm-SecureBootUEFI -ErrorAction Stop })
          }
          cs = [ordered]@{
            manufacturer = $cs.Manufacturer; model = $cs.Model; type = $cs.SystemType; totalMem = $cs.TotalPhysicalMemory
            domain = $cs.Domain; partOfDomain = $cs.PartOfDomain; pcType = $cs.PCSystemType
          }
          cpu = @(Get-CimInstance Win32_Processor | ForEach-Object { [ordered]@{
            name = $_.Name.Trim(); maker = $_.Manufacturer; cores = $_.NumberOfCores; threads = $_.NumberOfLogicalProcessors
            max = $_.MaxClockSpeed; cur = $_.CurrentClockSpeed; l2 = $_.L2CacheSize; l3 = $_.L3CacheSize; socket = $_.SocketDesignation
            virt = $_.VirtualizationFirmwareEnabled; id = $_.ProcessorId; desc = $_.Description; addr = $_.AddressWidth } })
          board = (Get-CimInstance Win32_BaseBoard | Select-Object Manufacturer, Product, Version, SerialNumber)
          bios = (Get-CimInstance Win32_BIOS | Select-Object Manufacturer, SMBIOSBIOSVersion, @{n='Date';e={D $_.ReleaseDate}}, SMBIOSMajorVersion, SMBIOSMinorVersion)
          memArray = @(Get-CimInstance Win32_PhysicalMemoryArray | Select-Object MemoryDevices, MaxCapacityEx)
          mem = @(Get-CimInstance Win32_PhysicalMemory | ForEach-Object { [ordered]@{
            slot = $_.DeviceLocator; bank = $_.BankLabel; maker = $_.Manufacturer; part = ([string]$_.PartNumber).Trim(); serial = $_.SerialNumber
            cap = $_.Capacity; speed = $_.Speed; conf = $_.ConfiguredClockSpeed; type = $_.SMBIOSMemoryType; form = $_.FormFactor
            volt = $_.ConfiguredVoltage; width = $_.DataWidth } })
          gpu = @(Get-CimInstance Win32_VideoController | ForEach-Object { $n = $_.Name; [ordered]@{
            name = $n; maker = $_.AdapterCompatibility; driver = $_.DriverVersion; driverDate = D $_.DriverDate; proc = $_.VideoProcessor
            ram = $_.AdapterRAM; mem = ($gpuReg | Where-Object { $_.desc -eq $n } | Select-Object -First 1).mem
            w = $_.CurrentHorizontalResolution; h = $_.CurrentVerticalResolution; hz = $_.CurrentRefreshRate; bits = $_.CurrentBitsPerPixel; status = $_.Status } })
          monitors = @(Safe { Get-CimInstance -Namespace root\wmi -ClassName WmiMonitorID -ErrorAction Stop | ForEach-Object {
            $inst = $_.InstanceName; $par = $monParams | Where-Object { $_.InstanceName -eq $inst } | Select-Object -First 1
            [ordered]@{
              name = (-join ($_.UserFriendlyName | Where-Object { $_ } | ForEach-Object { [char]$_ }))
              maker = (-join ($_.ManufacturerName | Where-Object { $_ } | ForEach-Object { [char]$_ }))
              year = $_.YearOfManufacture; wcm = $par.MaxHorizontalImageSize; hcm = $par.MaxVerticalImageSize } } })
          disks = @(Safe { Get-PhysicalDisk -ErrorAction Stop | ForEach-Object { $rc = Safe { $_ | Get-StorageReliabilityCounter -ErrorAction Stop }; [ordered]@{
            name = $_.FriendlyName; media = [string]$_.MediaType; bus = [string]$_.BusType; size = $_.Size; health = [string]$_.HealthStatus
            serial = ([string]$_.SerialNumber).Trim(); fw = $_.FirmwareVersion; temp = $rc.Temperature; hours = $rc.PowerOnHours; wear = $rc.Wear; spindle = $_.SpindleSpeed } } })
          volumes = @(Get-CimInstance Win32_LogicalDisk | ForEach-Object { [ordered]@{
            id = $_.DeviceID; label = $_.VolumeName; fs = $_.FileSystem; size = $_.Size; free = $_.FreeSpace; type = $_.DriveType } })
          net = @(Get-CimInstance Win32_NetworkAdapter -Filter 'PhysicalAdapter=True' | ForEach-Object { $i = $_.Index; $cfg = $nicCfg | Where-Object { $_.Index -eq $i } | Select-Object -First 1; [ordered]@{
            name = $_.Name; maker = $_.Manufacturer; mac = $_.MACAddress; speed = $_.Speed; enabled = $_.NetEnabled; conn = $_.NetConnectionID
            ip = @($cfg.IPAddress); gw = @($cfg.DefaultIPGateway); dns = @($cfg.DNSServerSearchOrder); dhcp = $cfg.DHCPEnabled } })
          sound = @(Get-CimInstance Win32_SoundDevice | Select-Object Name, Manufacturer, Status)
          battery = @(Get-CimInstance Win32_Battery | Select-Object Name, EstimatedChargeRemaining, BatteryStatus, EstimatedRunTime)
          tpm = (Safe { Get-CimInstance -Namespace root\cimv2\Security\MicrosoftTpm -ClassName Win32_Tpm -ErrorAction Stop | Select-Object IsEnabled_InitialValue, IsActivated_InitialValue, SpecVersion, ManufacturerVersion })
          av = @(Safe { Get-CimInstance -Namespace root/SecurityCenter2 -ClassName AntiVirusProduct -ErrorAction Stop | Select-Object -ExpandProperty displayName })
        }
        $result | ConvertTo-Json -Depth 6 -Compress
        """;

    public static async Task<(PcSummary Summary, List<InfoSection> Sections)?> LoadAsync()
    {
        var json = await PowerShellRunner.RunJsonAsync(Script, TimeSpan.FromSeconds(90));
        if (json is not { } root) return null;
        return Build(root);
    }

    private static (PcSummary, List<InfoSection>) Build(JsonElement r)
    {
        var sections = new List<InfoSection>();
        var os = r.Obj("os");
        var cs = r.Obj("cs");

        // ---- Система ----
        // Не LastBootUpTime: при «быстром запуске» Windows он не обновляется (см. BootInfo)
        SystemInfo.BootInfo.Invalidate();
        var boot = SystemInfo.BootInfo.PowerOnTime;
        var wake = SystemInfo.BootInfo.LastWake;
        var osName = $"{os.Str("caption")?.Replace("Microsoft ", "").Replace("Майкрософт ", "")} {os.Str("display")}".Trim();
        sections.Add(new InfoSection("", L.T("Система"), [new InfoGroup(null, Items(
            (L.T("Имя компьютера"), os.Str("computer")),
            (L.T("Пользователь"), os.Str("user")),
            (L.T("Операционная система"), osName),
            (L.T("Версия / сборка"), L.F("{0} (сборка {1}.{2})", os.Str("version"), os.Str("build"), os.Raw("ubr"))),
            (L.T("Разрядность"), L.IsEnglish ? (Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit") : os.Str("arch")),
            (L.T("Дата установки Windows"), Dt(os.Date("installed"))),
            (L.T("Последнее включение"), Dt(boot)),
            (L.T("Время работы"), Uptime(DateTime.Now - boot)),
            (L.T("Выход из спящего режима"), Dt(wake)),
            (L.T("Изготовитель / модель"), Join(Clean(cs.Str("manufacturer")), Clean(cs.Str("model")))),
            (L.T("Тип компьютера"), cs.Int("pcType") switch { 1 => L.T("Настольный"), 2 => L.T("Ноутбук / мобильный"), 3 => L.T("Рабочая станция"), 4 or 5 => L.T("Сервер"), 8 => L.T("Планшет"), _ => null }),
            (cs.Bool("partOfDomain") == true ? L.T("Домен") : L.T("Рабочая группа"), cs.Str("domain")),
            (L.T("Язык и региональные стандарты"), L.IsEnglish ? CultureInfo.CurrentCulture.EnglishName : os.Str("locale")),
            (L.T("Режим загрузки"), os.Int("firmware") switch { 2 => "UEFI", 1 => "Legacy BIOS", _ => null }),
            (L.T("Безопасная загрузка (Secure Boot)"), os.Bool("secureBoot") switch { true => L.T("Включена"), false => L.T("Выключена"), _ => null }),
            (L.T("Папка Windows"), os.Str("dir"))))]));

        // ---- Процессор ----
        var cpus = r.Arr("cpu").ToList();
        var cpuGroups = cpus.Select((c, i) => new InfoGroup(cpus.Count > 1 ? L.F("Процессор {0}", i + 1) : null, Items(
            (L.T("Модель"), c.Str("name")),
            (L.T("Производитель"), Maker(c.Str("maker"))),
            (L.T("Ядра / потоки"), L.F("{0} ядер / {1} потоков", c.Int("cores"), c.Int("threads"))),
            (L.T("Базовая частота"), Mhz(c.Int("max"))),
            (L.T("Текущая частота"), Mhz(c.Int("cur"))),
            (L.T("Кэш L2"), c.Int("l2") > 0 ? Format.Size(c.Int("l2") * 1024L) : null),
            (L.T("Кэш L3"), c.Int("l3") > 0 ? Format.Size(c.Int("l3") * 1024L) : null),
            (L.T("Сокет"), c.Str("socket")),
            (L.T("Разрядность"), c.Int("addr") > 0 ? L.F("{0}-бит", c.Int("addr")) : null),
            (L.T("Виртуализация в BIOS"), c.Bool("virt") switch { true => L.T("Включена"), false => L.T("Выключена"), _ => null }),
            (L.T("Идентификатор"), c.Str("desc"))))).ToList();
        sections.Add(new InfoSection("", L.T("Процессор"), cpuGroups));

        // ---- Материнская плата и BIOS ----
        var board = r.Obj("board");
        var bios = r.Obj("bios");
        sections.Add(new InfoSection("", L.T("Материнская плата и BIOS"), [
            new InfoGroup(L.T("Материнская плата"), Items(
                (L.T("Производитель"), board.Str("Manufacturer")),
                (L.T("Модель"), board.Str("Product")),
                (L.T("Ревизия"), board.Str("Version")),
                (L.T("Серийный номер"), Clean(board.Str("SerialNumber"))))),
            new InfoGroup("BIOS / UEFI", Items(
                (L.T("Производитель"), bios.Str("Manufacturer")),
                (L.T("Версия"), bios.Str("SMBIOSBIOSVersion")),
                (L.T("Дата выпуска"), bios.Date("Date")?.ToString("dd.MM.yyyy")),
                (L.T("Версия SMBIOS"), bios.Int("SMBIOSMajorVersion") > 0 ? $"{bios.Int("SMBIOSMajorVersion")}.{bios.Int("SMBIOSMinorVersion")}" : null))),
        ]));

        // ---- Оперативная память ----
        var mem = r.Arr("mem").ToList();
        var totalRam = cs.Long("totalMem");
        var slots = r.Arr("memArray").Sum(a => a.Int("MemoryDevices"));
        var memType = mem.Select(m => MemType(m.Int("type"))).FirstOrDefault(t => t is not null);
        var memSpeed = mem.Select(m => m.Int("conf") > 0 ? m.Int("conf") : m.Int("speed")).DefaultIfEmpty(0).Max();
        var ramGroups = new List<InfoGroup>
        {
            new(null, Items(
                (L.T("Всего установлено"), Format.Size(mem.Sum(m => m.Long("cap")))),
                (L.T("Доступно системе"), totalRam > 0 ? Format.Size(totalRam) : null),
                (L.T("Тип"), memType),
                (L.T("Скорость"), memSpeed > 0 ? L.F("{0} МТ/с (частота {1} МГц)", memSpeed, memSpeed / 2) : null),
                (L.T("Занято слотов"), slots > 0 ? L.F("{0} из {1}", mem.Count, slots) : mem.Count.ToString()),
                (L.T("Режим"), mem.Count >= 2 ? L.T("Многоканальный (если модули стоят в парных слотах)") : mem.Count == 1 ? L.T("Одноканальный") : null))),
        };
        ramGroups.AddRange(mem.Select(m => new InfoGroup(L.F("Модуль {0}", m.Str("slot")).Trim(), Items(
            (L.T("Объём"), Format.Size(m.Long("cap"))),
            (L.T("Производитель"), Clean(m.Str("maker"))),
            (L.T("Модель (Part Number)"), Clean(m.Str("part"))),
            (L.T("Тип / форм-фактор"), Join(MemType(m.Int("type")), m.Int("form") switch { 8 => "DIMM", 12 => "SO-DIMM", _ => null })),
            (L.T("Максимальная скорость"), m.Int("speed") > 0 ? L.F("{0} МТ/с", m.Int("speed")) : null),
            (L.T("Рабочая скорость"), m.Int("conf") > 0 ? L.F("{0} МТ/с ({1} МГц)", m.Int("conf"), m.Int("conf") / 2) : null),
            (L.T("Напряжение"), m.Int("volt") > 0 ? L.F("{0:0.00} В", m.Int("volt") / 1000.0) : null),
            (L.T("Банк"), m.Str("bank")),
            (L.T("Серийный номер"), Clean(m.Str("serial")))))));
        sections.Add(new InfoSection("", L.T("Оперативная память"), ramGroups));

        // ---- Видеокарты ----
        var gpus = r.Arr("gpu").ToList();
        sections.Add(new InfoSection("", L.T("Видеокарты"), gpus.Select(g =>
        {
            var vram = g.Long("mem") > 0 ? g.Long("mem") : g.Long("ram");
            return new InfoGroup(g.Str("name"), Items(
                (L.T("Производитель"), Maker(g.Str("maker"))),
                (L.T("Видеопамять"), vram > 0 ? Format.Size(vram) : null),
                (L.T("Графический процессор"), g.Str("proc")),
                (L.T("Текущий режим"), g.Int("w") > 0 ? L.F("{0} × {1}, {2} Гц, {3} бит", g.Int("w"), g.Int("h"), g.Int("hz"), g.Int("bits")) : null),
                (L.T("Версия драйвера"), g.Str("driver")),
                (L.T("Дата драйвера"), g.Date("driverDate")?.ToString("dd.MM.yyyy")),
                (L.T("Состояние"), g.Str("status") == "OK" ? L.T("Работает нормально") : g.Str("status"))));
        }).ToList()));

        // ---- Мониторы ----
        var monitors = r.Arr("monitors").ToList();
        if (monitors.Count > 0)
            sections.Add(new InfoSection("", L.T("Мониторы"), monitors.Select((m, i) =>
            {
                var w = m.Int("wcm");
                var h = m.Int("hcm");
                var diag = w > 0 && h > 0 ? Math.Sqrt(w * w + h * h) / 2.54 : 0;
                return new InfoGroup(string.IsNullOrWhiteSpace(m.Str("name")) ? L.F("Монитор {0}", i + 1) : m.Str("name"), Items(
                    (L.T("Производитель (код)"), m.Str("maker")),
                    (L.T("Размер экрана"), w > 0 ? L.F("{0} × {1} см (≈ {2:0.#}″)", w, h, diag) : null),
                    (L.T("Год выпуска"), m.Int("year") > 0 ? m.Int("year").ToString() : null)));
            }).ToList()));

        // ---- Накопители ----
        var disks = r.Arr("disks").ToList();
        var diskGroups = disks.Select(d => new InfoGroup(d.Str("name"), Items(
            (L.T("Объём"), Format.Size(d.Long("size"))),
            (L.T("Тип"), MediaType(d.Str("media"), d.Int("spindle"))),
            (L.T("Интерфейс"), d.Str("bus") switch { "NVMe" => "NVMe (PCI Express)", "SATA" => "SATA", "USB" => L.T("USB (внешний)"), "RAID" => "RAID", var x => x }),
            (L.T("Состояние"), d.Str("health") switch { "Healthy" => L.T("Исправен"), "Warning" => L.T("Есть предупреждения"), "Unhealthy" => L.T("Неисправен"), var x => x }),
            (L.T("Температура"), d.Int("temp") > 0 ? $"{d.Int("temp")} °C" : null),
            (L.T("Наработка"), d.Int("hours") > 0 ? L.F("{0:N0} ч", d.Int("hours")) : null),
            (L.T("Износ"), d.TryGetProperty("wear", out var wear) && wear.ValueKind == JsonValueKind.Number ? $"{wear.GetInt32()}%" : null),
            (L.T("Прошивка"), d.Str("fw")),
            (L.T("Серийный номер"), Clean(d.Str("serial")))))).ToList();
        var volumes = r.Arr("volumes").Where(v => v.Long("size") > 0).ToList();
        if (volumes.Count > 0)
            diskGroups.Add(new InfoGroup(L.T("Разделы (тома)"), volumes.Select(v => new InfoItem(
                $"{v.Str("id")} {v.Str("label")}".Trim(),
                L.F("{0} занято из {1} · {2}", Format.Size(v.Long("size") - v.Long("free")), Format.Size(v.Long("size")), v.Str("fs")))).ToList()));
        sections.Add(new InfoSection("", L.T("Накопители"), diskGroups));

        // ---- Сеть ----
        var nets = r.Arr("net").ToList();
        sections.Add(new InfoSection("", L.T("Сетевые адаптеры"), nets.Select(n => new InfoGroup(n.Str("name"), Items(
            (L.T("Подключение"), n.Str("conn")),
            (L.T("Состояние"), n.Bool("enabled") == true ? L.T("Подключено") : L.T("Отключено")),
            (L.T("Скорость"), n.Long("speed") is > 0 and < long.MaxValue / 2 ? FormatSpeed(n.Long("speed")) : null),
            (L.T("MAC-адрес"), n.Str("mac")),
            (L.T("IP-адреса"), JoinArr(n, "ip")),
            (L.T("Шлюз"), JoinArr(n, "gw")),
            (L.T("DNS-серверы"), JoinArr(n, "dns")),
            ("DHCP", n.Bool("dhcp") switch { true => L.T("Включён"), false => L.T("Выключен"), _ => null }),
            (L.T("Производитель"), n.Str("maker"))))).ToList()));

        // ---- Звук ----
        var sound = r.Arr("sound").ToList();
        if (sound.Count > 0)
            sections.Add(new InfoSection("", L.T("Звуковые устройства"), [new InfoGroup(null,
                sound.Select(s => new InfoItem(s.Str("Name") ?? L.T("Устройство"), Join(s.Str("Manufacturer"), s.Str("Status") == "OK" ? L.T("работает") : s.Str("Status")) ?? "—")).ToList())]));

        // ---- Питание ----
        var batteries = r.Arr("battery").ToList();
        if (batteries.Count > 0)
            sections.Add(new InfoSection("", L.T("Батарея"), batteries.Select(bt => new InfoGroup(bt.Str("Name"), Items(
                (L.T("Заряд"), bt.Int("EstimatedChargeRemaining") > 0 ? $"{bt.Int("EstimatedChargeRemaining")}%" : null),
                (L.T("Состояние"), bt.Int("BatteryStatus") switch { 1 => L.T("Разряжается"), 2 => L.T("Подключено к сети"), 3 => L.T("Полностью заряжена"), 6 or 7 or 8 or 9 => L.T("Заряжается"), _ => null }),
                (L.T("Осталось работы"), bt.Int("EstimatedRunTime") is > 0 and < 10000 ? L.F("{0} ч {1} мин", bt.Int("EstimatedRunTime") / 60, bt.Int("EstimatedRunTime") % 60) : null)))).ToList()));

        // ---- Безопасность ----
        var tpm = r.Obj("tpm");
        var avList = r.Arr("av").Select(a => a.GetString()).Where(a => !string.IsNullOrEmpty(a)).Distinct().ToList();
        sections.Add(new InfoSection("", L.T("Безопасность"), [new InfoGroup(null, Items(
            (L.T("Модуль TPM"), tpm.ValueKind == JsonValueKind.Object
                ? (tpm.Bool("IsEnabled_InitialValue") == true ? L.T("Включён") : L.T("Выключен")) + (tpm.Str("SpecVersion") is { } sv ? L.F(" · версия {0}", sv.Split(',')[0].Trim()) : "")
                : L.T("Не обнаружен или недоступен")),
            (L.T("Безопасная загрузка"), os.Bool("secureBoot") switch { true => L.T("Включена"), false => L.T("Выключена"), _ => L.T("Не поддерживается или недоступна") }),
            (L.T("Антивирусы в системе"), avList.Count > 0 ? string.Join(", ", avList) : null)))]));

        // ---- Сводка ----
        var gpuNames = string.Join(", ", gpus.Select(g => g.Str("name")).Where(n => !string.IsNullOrEmpty(n)));
        var storage = disks.Count > 0
            ? string.Join(", ", disks.Select(d => $"{Format.Size(d.Long("size"))} {MediaType(d.Str("media"), d.Int("spindle"))}"))
            : null;
        var summary = new PcSummary(
            os.Str("computer") ?? L.T("Компьютер"),
            osName,
            cpus.FirstOrDefault().ValueKind == JsonValueKind.Object ? cpus[0].Str("name") ?? "—" : "—",
            $"{Format.Size(mem.Sum(m => m.Long("cap")))} {memType} {(memSpeed > 0 ? memSpeed + L.T(" МТ/с") : "")}".Trim(),
            string.IsNullOrEmpty(gpuNames) ? "—" : gpuNames,
            storage ?? "—",
            Join(board.Str("Manufacturer"), board.Str("Product")) ?? "—");

        foreach (var s in sections) s.Groups.RemoveAll(g => g.Items.Count == 0);
        sections.RemoveAll(s => s.Groups.Count == 0);
        return (summary, sections);
    }

    /// <summary>Текстовый отчёт для копирования.</summary>
    public static string ToText(PcSummary s, List<InfoSection> sections)
    {
        var sb = new StringBuilder();
        sb.AppendLine(L.F("Сведения о ПК «{0}» — FullUtilities, {1:dd.MM.yyyy HH:mm}", s.ComputerName, DateTime.Now));
        foreach (var sec in sections)
        {
            sb.AppendLine().AppendLine($"=== {sec.Title} ===");
            foreach (var g in sec.Groups)
            {
                if (g.Title is not null) sb.AppendLine($"-- {g.Title}");
                foreach (var i in g.Items) sb.AppendLine($"{i.Key}: {i.Value}");
            }
        }
        return sb.ToString();
    }

    // ---------------- Вспомогательное ----------------

    private static List<InfoItem> Items(params (string Key, string? Value)[] items) =>
        items.Where(i => !string.IsNullOrWhiteSpace(i.Value)).Select(i => new InfoItem(i.Key, i.Value!.Trim())).ToList();

    private static string? Join(params string?[] parts)
    {
        var p = parts.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()).ToList();
        return p.Count == 0 ? null : string.Join(" · ", p);
    }

    private static string? JoinArr(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var a) || a.ValueKind != JsonValueKind.Array) return null;
        var items = a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()).Where(x => !string.IsNullOrEmpty(x)).ToList();
        return items.Count == 0 ? null : string.Join(", ", items);
    }

    private static string? Clean(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        string[] placeholders = ["Default string", "To be filled by O.E.M.", "Not Specified", "None", "0000000000000000", "Unknown", "System Product Name", "System manufacturer", "Not Applicable"];
        return placeholders.Any(p => s.Equals(p, StringComparison.OrdinalIgnoreCase)) ? null : s;
    }

    private static string? Maker(string? m) => m switch
    {
        "GenuineIntel" => "Intel",
        "AuthenticAMD" => "AMD",
        "Advanced Micro Devices, Inc." => "AMD",
        _ => m,
    };

    private static string? Mhz(int mhz) => mhz <= 0 ? null : mhz >= 1000 ? L.F("{0:0.00} ГГц", mhz / 1000.0) : L.F("{0} МГц", mhz);

    private static string? Dt(DateTime? d) => d?.ToString("dd.MM.yyyy HH:mm");

    private static string Uptime(TimeSpan u) => u.TotalDays >= 1
        ? L.F("{0} дн. {1} ч {2} мин", (int)u.TotalDays, u.Hours, u.Minutes)
        : L.F("{0} ч {1} мин", u.Hours, u.Minutes);

    private static string FormatSpeed(long bps) => bps >= 1_000_000_000 ? L.F("{0:0.#} Гбит/с", bps / 1e9) : L.F("{0:0} Мбит/с", bps / 1e6);

    private static string? MemType(int t) => t switch
    {
        20 => "DDR", 21 => "DDR2", 24 => "DDR3", 26 => "DDR4", 27 => "LPDDR", 28 => "LPDDR2", 29 => "LPDDR3",
        30 => "LPDDR4", 34 => "DDR5", 35 => "LPDDR5", _ => null,
    };

    private static string MediaType(string? media, int spindle) => media switch
    {
        "SSD" => "SSD",
        "HDD" => spindle > 0 && spindle < 100000 ? L.F("HDD ({0} об/мин)", spindle) : "HDD",
        "SCM" => "SCM",
        _ => L.T("накопитель"),
    };

    // JSON-хелперы для вложенных объектов и массивов
    private static JsonElement Obj(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;

    private static IEnumerable<JsonElement> Arr(this JsonElement e, string name) =>
        !e.TryGetProperty(name, out var v) ? []
        : v.ValueKind == JsonValueKind.Array ? v.EnumerateArray()
        : v.ValueKind is JsonValueKind.Object or JsonValueKind.String ? [v] : [];

    private static string? Raw(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null
            ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText() : null;

    private static string? Str(this JsonElement e, string name) =>
        e.ValueKind != JsonValueKind.Object ? null
        : !e.TryGetProperty(name, out var v) ? null
        : v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.Array => string.Join(", ", v.EnumerateArray().Select(x => x.ToString())),
            _ => null,
        };

    private static int Int(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l)
            ? (int)Math.Clamp(l, int.MinValue, int.MaxValue) : 0;

    private static long Long(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? (v.TryGetInt64(out var l) ? l : (long)v.GetDouble()) : 0;

    private static bool? Bool(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean() : null;

    private static DateTime? Date(this JsonElement e, string name) =>
        DateTime.TryParse(e.Str(name), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d.ToLocalTime() : null;
}

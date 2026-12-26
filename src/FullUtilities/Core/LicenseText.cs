namespace FullUtilities.Core;

/// <summary>Раздел лицензионного соглашения: заголовок, абзацы и (необязательно) список пунктов.</summary>
public sealed record LicenseSection(string Title, string[] Paragraphs, string[]? Bullets = null);

/// <summary>
/// Лицензионное соглашение FullUtilities (окно «Помощь → О программе», страница установщика, файл LICENSE.txt).
/// Тексты на двух языках хранятся здесь целиком (не через L.T). При изменении — обновить и LICENSE.txt в корне проекта.
/// </summary>
public static class LicenseText
{
    public const string Owner = "mrsemkaz";
    public const string Year = "2026";

    public static string Copyright => $"© {Year} {Owner}. " + (L.IsEnglish ? "All rights reserved." : "Все права защищены.");

    public static string Title => L.IsEnglish ? "FullUtilities End User License Agreement" : "Лицензионное соглашение FullUtilities";

    public static string Acceptance => L.IsEnglish
        ? "By installing, copying or using FullUtilities you accept the terms of this agreement. If you do not accept them, do not install or use the program."
        : "Устанавливая, копируя или используя FullUtilities, вы принимаете условия этого соглашения. Если вы с ними не согласны, не устанавливайте и не используйте программу.";

    public static LicenseSection[] Sections => L.IsEnglish ? En : Ru;

    private static string Notices()
    {
        using var reader = new System.IO.StreamReader(typeof(LicenseText).Assembly.GetManifestResourceStream("FullUtilities.SensorNotices")!);
        return reader.ReadToEnd();
    }

    private static readonly LicenseSection[] Ru =
    [
        new("1. Правообладатель",
        [
            $"Автором и единственным правообладателем программы FullUtilities является {Owner} (Telegram @mrsemkaz, Discord mrsemkaz, e-mail semka007129@gmail.com).",
            "Исключительные права принадлежат правообладателю на всю программу целиком: исполняемые файлы, исходный код, интерфейс и дизайн, тексты, иконки, документацию и последующие версии. Программа охраняется законодательством об авторском праве и международными договорами (в том числе Бернской конвенцией).",
        ]),
        new("2. Лицензия",
        [
            "Программа распространяется бесплатно по закрытой (проприетарной) лицензии. Пользователь получает неисключительное, непередаваемое, бесплатное право использовать программу на условиях этого соглашения. Программа не продаётся — передаётся только право её использования; все права, прямо не предоставленные соглашением, сохраняются за правообладателем.",
        ]),
        new("3. Что разрешено",
        [],
        [
            "Установить программу на свой компьютер.",
            "Использовать программу локально на своём компьютере в личных некоммерческих целях.",
            "Удалить программу в любое время.",
        ]),
        new("4. Что запрещено",
        [
            "Без предварительного письменного разрешения правообладателя запрещается:",
        ],
        [
            "Любое коммерческое использование программы, в том числе в организациях, для оказания платных услуг (ремонт и обслуживание компьютеров и т. п.) или для извлечения прибыли иным способом.",
            "Продажа, сдача в аренду, распространение за плату, включение программы в платные продукты, сборки, сервисы и наборы программ.",
            "Распространение, публикация, размещение в открытом доступе и передача копий программы или её частей третьим лицам. Распространять программу вправе только правообладатель.",
            "Изменение, модификация, перевод, адаптация программы и создание на её основе производных работ.",
            "Декомпиляция, дизассемблирование, обратная разработка, извлечение и использование исходного кода, ресурсов и алгоритмов программы.",
            "Переписывание или воспроизведение кода программы вручную, а также с помощью искусственного интеллекта (нейросетей, генераторов кода и аналогичных инструментов) — включая повторение её кода, структуры, интерфейса и функциональности на основе программы или её исходного кода.",
            "Использование программы, её кода, текстов и интерфейса для обучения или настройки моделей искусственного интеллекта.",
            "Удаление или изменение сведений об авторстве, знаков охраны авторского права и текста этого соглашения.",
            "Использование названия и логотипа FullUtilities для своих продуктов и выдача программы за свою.",
        ]),
        new("5. Исходный код",
        [
            "Исходный код FullUtilities является конфиденциальной собственностью правообладателя, не публикуется и не передаётся пользователям. Получение доступа к исходному коду любым способом не даёт никаких прав на его использование, копирование, изменение или распространение.",
        ]),
        new("6. Конфиденциальность",
        [
            "Программа работает локально и не собирает, не отправляет и не продаёт ваши данные. Настройки и журналы хранятся только на вашем компьютере (%LocalAppData%\\FullUtilities), карантин — в %ProgramData%\\FullUtilities. Проверку на вирусы выполняет встроенный в Windows движок Microsoft Defender.",
        ]),
        new("7. Отказ от гарантий и ограничение ответственности",
        [
            "Программа предоставляется «как есть», без каких-либо гарантий. Правообладатель не несёт ответственности за прямой или косвенный ущерб, потерю данных или сбои в работе компьютера, возникшие в результате использования или невозможности использования программы. Удаление программ, файлов и зависимостей, а также ремонт системы выполняются по решению пользователя — перед ними рекомендуется создавать резервные копии важных данных.",
        ]),
        new("8. Прекращение действия",
        [
            "Соглашение действует с момента установки программы. При нарушении любого из его условий право использования прекращается автоматически: программу и все её копии нужно удалить. Правообладатель вправе защищать свои права в порядке, предусмотренном законодательством, в том числе требовать прекращения нарушения и возмещения убытков.",
        ]),
        new("9. Сторонние компоненты",
        [
            "К сторонним компонентам применяются их собственные лицензии. Исходные тексты библиотек мониторинга доступны по ссылкам ниже. По вашему подтверждению программа может обратиться к GitHub за отдельным установщиком PawnIO. Драйвер остаётся в системе после удаления FullUtilities.", Notices(),
            "Программа использует платформу .NET (Microsoft, лицензия MIT) и стандартные компоненты Windows (Microsoft Defender, SFC, DISM, CHKDSK и др.). Microsoft, Windows и другие названия являются товарными знаками их владельцев; права на них этим соглашением не затрагиваются.",
        ]),
        new("10. Разрешения и связь",
        [
            "По вопросам использования, распространения, сотрудничества и получения разрешений обращайтесь к правообладателю: Telegram @mrsemkaz, Discord mrsemkaz, e-mail semka007129@gmail.com.",
        ]),
    ];

    private static readonly LicenseSection[] En =
    [
        new("1. Copyright holder",
        [
            $"The author and sole copyright holder of FullUtilities is {Owner} (Telegram @mrsemkaz, Discord mrsemkaz, e-mail semka007129@gmail.com).",
            "The exclusive rights cover the entire program: executable files, source code, interface and design, texts, icons, documentation and future versions. The program is protected by copyright laws and international treaties (including the Berne Convention).",
        ]),
        new("2. License",
        [
            "The program is distributed free of charge under a closed (proprietary) license. The user receives a non-exclusive, non-transferable, free right to use the program under the terms of this agreement. The program is licensed, not sold; all rights not expressly granted by this agreement are reserved by the copyright holder.",
        ]),
        new("3. What you may do",
        [],
        [
            "Install the program on your own computer.",
            "Use the program locally on your own computer for personal, non-commercial purposes.",
            "Uninstall the program at any time.",
        ]),
        new("4. What is prohibited",
        [
            "Without prior written permission of the copyright holder it is prohibited to:",
        ],
        [
            "Use the program commercially in any way, including in organizations, to provide paid services (computer repair and maintenance, etc.) or to make a profit in any other way.",
            "Sell, rent, distribute for a fee, or include the program in paid products, bundles, services or software packs.",
            "Distribute, publish, make publicly available or transfer copies of the program or its parts to third parties. Only the copyright holder may distribute the program.",
            "Change, modify, translate or adapt the program, or create derivative works based on it.",
            "Decompile, disassemble, reverse engineer, extract or use the source code, resources and algorithms of the program.",
            "Rewrite or reproduce the program's code manually or with artificial intelligence (neural networks, code generators and similar tools), including recreating its code, structure, interface and functionality based on the program or its source code.",
            "Use the program, its code, texts and interface to train or fine-tune artificial intelligence models.",
            "Remove or alter authorship information, copyright notices and the text of this agreement.",
            "Use the FullUtilities name and logo for your own products or present the program as your own.",
        ]),
        new("5. Source code",
        [
            "The source code of FullUtilities is confidential property of the copyright holder; it is not published or provided to users. Gaining access to the source code by any means grants no rights to use, copy, modify or distribute it.",
        ]),
        new("6. Privacy",
        [
            "The program works locally and does not collect, send or sell your data. Settings and logs are stored only on your computer (%LocalAppData%\\FullUtilities), the quarantine in %ProgramData%\\FullUtilities. Virus scanning is performed by the Microsoft Defender engine built into Windows.",
        ]),
        new("7. Disclaimer of warranty and limitation of liability",
        [
            "The program is provided \"as is\" without any warranties. The copyright holder is not liable for any direct or indirect damage, data loss or computer malfunction resulting from the use of or inability to use the program. Removing programs, files and dependencies and repairing the system are done at the user's discretion — back up important data before doing so.",
        ]),
        new("8. Termination",
        [
            "This agreement is effective from the moment the program is installed. If any of its terms is violated, the right to use the program terminates automatically, and the program and all its copies must be deleted. The copyright holder may protect their rights as provided by law, including demanding that the violation stop and claiming damages.",
        ]),
        new("9. Third-party components",
        [
            "Third-party components are governed by their own licenses. Monitoring library sources are linked below. With your confirmation the program may contact GitHub for the separate PawnIO installer. The driver remains installed after FullUtilities is removed.", Notices(),
            "The program uses the .NET platform (Microsoft, MIT license) and standard Windows components (Microsoft Defender, SFC, DISM, CHKDSK, etc.). Microsoft, Windows and other names are trademarks of their respective owners; rights to them are not affected by this agreement.",
        ]),
        new("10. Permissions and contact",
        [
            "For questions about use, distribution, cooperation and permissions, contact the copyright holder: Telegram @mrsemkaz, Discord mrsemkaz, e-mail semka007129@gmail.com.",
        ]),
    ];

    /// <summary>Текст соглашения одной строкой (для копирования и файла LICENSE.txt).</summary>
    public static string ToPlainText()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(Title).AppendLine(Copyright).AppendLine();
        foreach (var s in Sections)
        {
            sb.AppendLine(s.Title);
            foreach (var p in s.Paragraphs) sb.AppendLine(p);
            if (s.Bullets is { } b) foreach (var x in b) sb.AppendLine(" • " + x);
            sb.AppendLine();
        }
        sb.AppendLine(Acceptance);
        return sb.ToString();
    }
}

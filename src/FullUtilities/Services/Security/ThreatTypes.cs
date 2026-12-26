namespace FullUtilities.Services.Security;

/// <summary>Русские названия типов угроз по имени Defender («Trojan:Win32/…») или коду категории.</summary>
public static class ThreatTypes
{
    private static readonly Dictionary<string, string> ByPrefix = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Trojan"] = L.T("Троян"),
        ["TrojanDownloader"] = L.T("Троян-загрузчик"),
        ["TrojanDropper"] = L.T("Троян-установщик"),
        ["TrojanSpy"] = L.T("Троян-шпион"),
        ["PWS"] = L.T("Похититель паролей"),
        ["Backdoor"] = L.T("Бэкдор"),
        ["Virus"] = L.T("Вирус"),
        ["Worm"] = L.T("Червь"),
        ["Ransom"] = L.T("Вымогатель"),
        ["Exploit"] = L.T("Эксплойт"),
        ["Adware"] = L.T("Рекламное ПО"),
        ["Spyware"] = L.T("Шпионское ПО"),
        ["Monitoring"] = L.T("Программа слежения"),
        ["Rogue"] = L.T("Поддельный антивирус"),
        ["Dialer"] = L.T("Дозвонщик"),
        ["BrowserModifier"] = L.T("Изменение браузера"),
        ["PUA"] = L.T("Нежелательное ПО"),
        ["PUADlManager"] = L.T("Нежелательное ПО"),
        ["SoftwareBundler"] = L.T("Нежелательное ПО (сборщик)"),
        ["HackTool"] = L.T("Хакерская утилита"),
        ["RemoteAccess"] = L.T("Удалённый доступ"),
        ["Joke"] = L.T("Программа-шутка"),
        ["Behavior"] = L.T("Подозрительное поведение"),
        ["Program"] = L.T("Нежелательная программа"),
        ["Misleading"] = L.T("Вводящая в заблуждение программа"),
        ["Phish"] = L.T("Фишинг"),
        ["CoinMiner"] = L.T("Скрытый майнер"),
        ["Tool"] = L.T("Потенциально опасная утилита"),
        ["DoS"] = L.T("Атака «отказ в обслуживании»"),
    };

    private static readonly Dictionary<int, string> ByCategory = new()
    {
        [1] = L.T("Рекламное ПО"), [2] = L.T("Шпионское ПО"), [3] = L.T("Похититель паролей"), [4] = L.T("Троян-загрузчик"),
        [5] = L.T("Червь"), [6] = L.T("Бэкдор"), [7] = L.T("Троян удалённого доступа"), [8] = L.T("Троян"), [10] = L.T("Кейлоггер"),
        [12] = L.T("Программа слежения"), [13] = L.T("Изменение браузера"), [21] = L.T("Нежелательное ПО (сборщик)"),
        [25] = L.T("Удалённый доступ"), [27] = L.T("Нежелательное ПО"), [30] = L.T("Эксплойт"), [34] = L.T("Потенциально опасная утилита"),
        [37] = L.T("Троян-установщик"), [42] = L.T("Вирус"), [46] = L.T("Подозрительное поведение"), [50] = L.T("Вымогатель"),
    };

    public static string FromName(string name, int category)
    {
        var colon = name.IndexOf(':');
        if (colon > 0 && ByPrefix.TryGetValue(name[..colon], out var t)) return t;
        if (name.Contains("CoinMiner", StringComparison.OrdinalIgnoreCase)) return L.T("Скрытый майнер");
        return ByCategory.TryGetValue(category, out var c) ? c : L.T("Вредоносная программа");
    }
}

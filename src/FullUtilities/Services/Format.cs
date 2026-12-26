using FullUtilities.Core;

namespace FullUtilities.Services;

public static class Format
{
    public static string Size(long? bytes)
    {
        if (bytes is null or <= 0) return "—";
        double v = bytes.Value;
        string[] units = L.IsEnglish ? ["B", "KB", "MB", "GB", "TB"] : [L.T("Б"), L.T("КБ"), L.T("МБ"), L.T("ГБ"), L.T("ТБ")];
        var i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return v.ToString(i == 0 || v >= 100 ? "0" : "0.#", L.Culture) + " " + units[i];
    }

    public static string Date(DateTime? date) => date?.ToString(L.IsEnglish ? "MMM d, yyyy" : "dd.MM.yyyy", L.Culture) ?? "—";

    /// <summary>
    /// Число со словом в нужной форме. Формы передаются уже переведёнными (L.T):
    /// в русском — «программа / программы / программ», в английском — «program / programs / programs».
    /// </summary>
    public static string Plural(int n, string one, string few, string many)
    {
        if (L.IsEnglish) return $"{n} {(n == 1 ? one : many)}";
        var m10 = n % 10;
        var m100 = n % 100;
        var word = m10 == 1 && m100 != 11 ? one : m10 is >= 2 and <= 4 && m100 is < 12 or > 14 ? few : many;
        return $"{n} {word}";
    }
}

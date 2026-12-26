using System.IO;
using System.Text.Json;

namespace FullUtilities.Services;

/// <summary>Настройки пользователя (%LocalAppData%\FullUtilities\settings.json).</summary>
public sealed class AppSettings
{
    public double Width { get; set; } = 1180;
    public double Height { get; set; } = 740;
    public double? Left { get; set; }
    public double? Top { get; set; }
    public bool Maximized { get; set; }
    public bool SidebarCollapsed { get; set; }
    public string? LastModule { get; set; }

    /// <summary>Язык интерфейса: ru или en.</summary>
    public string Language { get; set; } = "ru";

    /// <summary>Тема оформления: dark (по умолчанию) или light.</summary>
    public string Theme { get; set; } = "dark";

    public static string DataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FullUtilities");

    private static string FilePath => Path.Combine(DataDir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { /* повреждённый файл — используем значения по умолчанию */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* не критично */ }
    }
}

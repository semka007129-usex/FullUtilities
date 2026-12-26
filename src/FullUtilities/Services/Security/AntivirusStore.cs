using System.IO;
using System.Text.Json;

namespace FullUtilities.Services.Security;

/// <summary>
/// Состояние антивируса между запусками (%LocalAppData%\FullUtilities\antivirus.json):
/// игнорируемые угрозы и дата последней проверки.
/// </summary>
public sealed class AntivirusStore
{
    public HashSet<string> Ignored { get; set; } = [];
    public DateTime? LastScan { get; set; }
    public string? LastScanKind { get; set; }

    private static string FilePath => Path.Combine(AppSettings.DataDir, "antivirus.json");

    public static AntivirusStore Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AntivirusStore>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

using System.IO;
using System.Text.Json;

namespace FullUtilities.Services.Security;

public sealed class QuarantineEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string OriginalPath { get; set; } = "";
    public string ThreatName { get; set; } = "";
    public string TypeName { get; set; } = "";
    public DateTime Date { get; set; } = DateTime.Now;
    public long Size { get; set; }

    public string FileName => Path.GetFileName(OriginalPath);
    public string DateText => Date.ToString("dd.MM.yyyy HH:mm");
    public string SizeText => Format.Size(Size);
}

/// <summary>
/// Карантин FullUtilities: файл переносится в %ProgramData%\FullUtilities\Quarantine в
/// зашифрованном (XOR) виде без расширения — запустить его оттуда невозможно.
/// </summary>
public static class QuarantineService
{
    private const byte Key = 0xA7;
    private static readonly object Sync = new();

    public static string Dir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "FullUtilities", "Quarantine");

    private static string IndexPath => Path.Combine(Dir, "index.json");

    public static List<QuarantineEntry> Load()
    {
        lock (Sync)
        {
            try
            {
                if (File.Exists(IndexPath))
                    return JsonSerializer.Deserialize<List<QuarantineEntry>>(File.ReadAllText(IndexPath)) ?? [];
            }
            catch { }
            return [];
        }
    }

    private static void Save(List<QuarantineEntry> list)
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(IndexPath, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static int Count => Load().Count;

    /// <summary>Перемещает файл в карантин. Возвращает текст ошибки или null.</summary>
    public static string? Add(string path, string threatName, string typeName)
    {
        if (!File.Exists(path)) return L.T("Файл не найден — возможно, его уже обезвредил Защитник Windows");
        var entry = new QuarantineEntry { OriginalPath = path, ThreatName = threatName, TypeName = typeName };
        try
        {
            Directory.CreateDirectory(Dir);
            var stored = Path.Combine(Dir, entry.Id + ".q");
            entry.Size = new FileInfo(path).Length;
            Transform(path, stored);
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
            lock (Sync)
            {
                var list = Load();
                list.Add(entry);
                Save(list);
            }
            return null;
        }
        catch (UnauthorizedAccessException) { return L.T("Нет доступа к файлу (его может блокировать Защитник Windows)"); }
        catch (IOException ex) { return L.T("Файл занят или заблокирован: ") + ex.Message; }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Возвращает файл на исходное место.</summary>
    public static string? Restore(QuarantineEntry entry)
    {
        var stored = Path.Combine(Dir, entry.Id + ".q");
        if (!File.Exists(stored)) return L.T("Файл карантина не найден");
        try
        {
            if (File.Exists(entry.OriginalPath)) return L.T("На исходном месте уже есть файл с таким именем");
            Directory.CreateDirectory(Path.GetDirectoryName(entry.OriginalPath)!);
            Transform(stored, entry.OriginalPath);
            File.Delete(stored);
            Remove(entry.Id);
            AppLog.Info("quarantine.restore", L.F("Восстановлено из карантина: {0}", entry.OriginalPath));
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Окончательно удаляет файл из карантина (и с ПК).</summary>
    public static string? Delete(QuarantineEntry entry)
    {
        try
        {
            var stored = Path.Combine(Dir, entry.Id + ".q");
            if (File.Exists(stored)) File.Delete(stored);
            Remove(entry.Id);
            AppLog.Info("quarantine.delete", L.F("Удалено из карантина: {0}", entry.OriginalPath));
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    private static void Remove(string id)
    {
        lock (Sync)
        {
            var list = Load();
            list.RemoveAll(e => e.Id == id);
            Save(list);
        }
    }

    private static void Transform(string from, string to)
    {
        using var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new FileStream(to, FileMode.CreateNew, FileAccess.Write);
        var buffer = new byte[81920];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (var i = 0; i < read; i++) buffer[i] ^= Key;
            output.Write(buffer, 0, read);
        }
    }
}

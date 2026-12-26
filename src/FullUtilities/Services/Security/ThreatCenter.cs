using System.IO;

namespace FullUtilities.Services.Security;

/// <summary>Сводный список угроз и действия над ними (удалить / в карантин / игнорировать).</summary>
public static class ThreatCenter
{
    /// <summary>Состояние читается с диска при каждом обращении: его меняют и другие процессы (фоновая проверка).</summary>
    public static AntivirusStore Store => AntivirusStore.Load();

    /// <summary>Возникает после изменения списка угроз или карантина.</summary>
    public static event Action? Changed;

    public static void NotifyChanged() => Changed?.Invoke();

    /// <summary>Все известные угрозы, кроме игнорируемых. Активные — первыми.</summary>
    public static async Task<List<ThreatItem>> LoadAsync()
    {
        var defender = await DefenderService.GetThreatsAsync();
        var autoruns = await Task.Run(AutorunChecker.Check);
        var ignored = Store.Ignored;
        return defender.Concat(autoruns)
            .Where(t => !ignored.Contains(t.Id))
            .OrderByDescending(t => t.IsActive).ThenByDescending(t => t.Severity).ThenByDescending(t => t.DetectedAt)
            .ToList();
    }

    public static ThreatSeverity Level(IEnumerable<ThreatItem> threats) =>
        threats.Where(t => t.IsActive).Select(t => t.Severity).DefaultIfEmpty(ThreatSeverity.None).Max();

    /// <summary>Удаляет файл угрозы с ПК. Возвращает текст результата.</summary>
    public static string Delete(ThreatItem t)
    {
        AppLog.Info("threat.delete", L.F("Удаление угрозы {0} · {1}", t.Name, t.Location));
        string result;
        if (t.FilePath is not null && File.Exists(t.FilePath))
        {
            var r = Cleaner.DeleteFile(t.FilePath);
            result = r switch
            {
                CleanResult.Deleted => L.F("Файл удалён: {0}", t.FilePath),
                CleanResult.ScheduledOnReboot => L.F("Файл будет удалён после перезагрузки: {0}", t.FilePath),
                _ => L.F("Не удалось удалить файл: {0}", t.FilePath),
            };
            if (r is not (CleanResult.Deleted or CleanResult.ScheduledOnReboot)) return result;
        }
        else
        {
            result = L.T("Файл уже обезврежен Защитником Windows — запись убрана из списка");
        }

        if (t.Origin == ThreatOrigin.Autorun) AutorunChecker.RemoveEntry(t);
        Ignore(t, notify: false);
        NotifyChanged();
        return result;
    }

    public static string Quarantine(ThreatItem t)
    {
        AppLog.Info("threat.quarantine", L.F("Угроза в карантин: {0} · {1}", t.Name, t.Location));
        if (t.FilePath is null) return L.T("У угрозы нет файла для помещения в карантин");
        var error = QuarantineService.Add(t.FilePath, t.Name, t.TypeName);
        if (error is not null) return error;
        if (t.Origin == ThreatOrigin.Autorun) AutorunChecker.RemoveEntry(t);
        Ignore(t, notify: false);
        NotifyChanged();
        return L.F("Перемещено в карантин: {0}", t.FilePath);
    }

    public static void Ignore(ThreatItem t, bool notify = true)
    {
        if (notify) AppLog.Info("threat.ignore", L.F("Угроза игнорируется: {0}", t.Name));
        var store = Store;
        store.Ignored.Add(t.Id);
        store.Save();
        if (notify) NotifyChanged();
    }

    /// <summary>Тип последней проверки на текущем языке (старые записи могли быть сохранены по-русски).</summary>
    public static string ScanKindText(string? kind) => kind switch
    {
        "Quick" => L.T("быстрая"),
        "Full" => L.T("полная"),
        "Custom" => L.T("выборочная"),
        null => "",
        _ => L.T(kind),
    };

    public static void MarkScanned(ScanKind kind)
    {
        var store = Store;
        store.LastScan = DateTime.Now;
        store.LastScanKind = kind.ToString(); // код (Quick/Full/Custom) — переводится при показе
        store.Save();
    }
}

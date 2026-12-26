using FullUtilities.Core;
using FullUtilities.Services;
using FullUtilities.UI.Controls;

namespace FullUtilities.Modules.Apps;

/// <summary>Полное удаление программы: деинсталлятор → поиск остатков → удаление остатков.</summary>
public static class AppUninstallFlow
{
    /// <returns>true — список программ нужно обновить.</returns>
    public static async Task<bool> RunAsync(InstalledApp app, OperationOverlay ov)
    {
        var e = app.Entry;
        var confirmed = await ov.ConfirmAsync(
            L.F("Удалить «{0}»?", e.DisplayName),
            L.T("Сначала будет запущен штатный деинсталлятор программы. Затем FullUtilities найдёт оставшиеся ") +
            L.T("папки, файлы, ярлыки и записи реестра (включая кэш и резервные копии установщика) и удалит их.\n\n") +
            L.T("Это действие нельзя отменить."),
            L.T("Удалить"), danger: true);
        if (!confirmed) return false;

        ov.Begin(L.F("Удаление «{0}»", e.DisplayName));
        AppLog.Info("app.uninstall.start", L.F("Начато удаление программы «{0}»", e.DisplayName));
        var installDir = LeftoverScanner.GuessInstallDir(e);
        if (installDir is not null) ov.Log(LogKind.Info, L.F("Папка программы: {0}", installDir));

        // 1. Штатный деинсталлятор
        ov.SetStatus(L.T("Работает деинсталлятор программы…"));
        using (var cts = new CancellationTokenSource())
        {
            ov.SetCancel(L.T("Не ждать деинсталлятор"), cts.Cancel);
            await UninstallerLauncher.RunAsync(e, preferSilent: false, ov, cts.Token);
            ov.ClearCancel();
        }
        await Task.Delay(700);

        if (e.StillExists())
        {
            var force = await ov.AskAsync(
                L.T("Запись о программе всё ещё есть в системе — возможно, удаление было отменено или деинсталлятор не сработал.\n\n") +
                L.T("Удалить программу принудительно вместе со всеми её файлами и записями реестра?"),
                L.T("Удалить принудительно"), L.T("Отмена"), danger: true);
            if (!force)
            {
                await ov.FinishAsync(false, L.T("Удаление отменено"));
                return false;
            }
        }

        // 2. Поиск остатков
        ov.SetStatus(L.T("Поиск остаточных файлов и записей реестра…"));
        var leftovers = await Task.Run(() => LeftoverScanner.Scan(e, installDir));
        if (leftovers.Count == 0)
        {
            ov.Log(LogKind.Success, L.T("Остатков не найдено"));
            AppLog.Info("app.uninstall", L.F("Программа «{0}» удалена, остатков нет", e.DisplayName));
            await ov.FinishAsync(true, L.T("Программа полностью удалена"));
            return true;
        }

        var chosen = await ov.ChooseAsync(
            L.F("Найдено остатков: {0}. Отмеченные элементы будут удалены безвозвратно:", leftovers.Count),
            leftovers.Select(l => new ChoiceItem { Glyph = l.Glyph, Text = l.Display, Tag = l }),
            L.T("Удалить выбранное"), L.T("Пропустить"));

        if (chosen is null || chosen.Count == 0)
        {
            ov.Log(LogKind.Warning, L.T("Удаление остатков пропущено"));
            AppLog.Info("app.uninstall", L.F("Программа «{0}» удалена, остатки оставлены", e.DisplayName));
            await ov.FinishAsync(true, L.T("Программа удалена, остатки оставлены"), warning: true);
            return true;
        }

        // 3. Удаление остатков
        ov.SetStatus(L.T("Удаление остатков…"));
        var (ok, reboot, failed) = await Task.Run(() => LeftoverScanner.Delete(chosen.Select(c => (Leftover)c.Tag!), ov));

        var summary = failed > 0
            ? L.F("Готово с ошибками: удалено {0}, не удалось {1}", ok, failed)
            : reboot > 0
                ? L.F("Удалено {0}; ещё {1} — после перезагрузки", ok, reboot)
                : L.T("Программа и все её остатки удалены");
        AppLog.Info("app.uninstall", L.F("Программа «{0}» удалена · {1}", e.DisplayName, summary));
        await ov.FinishAsync(failed == 0, summary, warning: reboot > 0);
        return true;
    }
}

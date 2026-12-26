using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using FullUtilities.Core;
using FullUtilities.Services;
using FullUtilities.Services.Security;
using FullUtilities.UI.Controls;
using Microsoft.Win32;

namespace FullUtilities.Modules.Repair;

/// <summary>Функции раздела «Ремонт ПК». Все длительные операции показываются в окне по центру.</summary>
public sealed class RepairActions(IAppHost host)
{
    private OperationOverlay Ov => host.Overlay;

    // ---------------- Встроенные средства Windows (SFC, DISM, CHKDSK) ----------------

    /// <summary>Запускает утилиту: во время работы виден только прогресс, вывод собирается для итога.</summary>
    private static async Task<(int? Code, List<string> Lines)> RunCollectAsync(string file, string args, Encoding encoding,
        Action<string> onProgress, CancellationToken ct)
    {
        var lines = new List<string>();
        int? code;
        try
        {
            code = await ProcessRunner.StreamAsync(file, args, encoding, (line, progress) =>
            {
                if (progress || line.Contains('%')) { onProgress(line); return; }
                if (lines.Count == 0 || lines[^1] != line) lines.Add(line);
            }, ct);
        }
        catch (Exception ex)
        {
            lines.Add(ex.Message);
            code = null;
        }
        return (code, lines);
    }

    /// <summary>Повреждённые и восстановленные системные файлы из журнала CBS (записи «[SR]» после <paramref name="since"/>).</summary>
    private static (List<string> Damaged, List<string> Unrepaired) ReadCbsLog(DateTime since)
    {
        var damaged = new List<string>();
        var unrepaired = new List<string>();
        var log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Logs", "CBS", "CBS.log");
        try
        {
            using var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            string? line;
            var nameRx = new System.Text.RegularExpressions.Regex(@"\[l:\d+(?:\{\d+\})?\]""([^""]+)""|'([^']+\.[a-z0-9]{2,4})'", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            while ((line = reader.ReadLine()) is not null)
            {
                if (!line.Contains("[SR]", StringComparison.Ordinal) || line.Length < 19) continue;
                if (!DateTime.TryParse(line[..19], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t) || t < since) continue;
                var bad = line.Contains("corrupt", StringComparison.OrdinalIgnoreCase) || line.Contains("do not match", StringComparison.OrdinalIgnoreCase)
                          || line.Contains("Cannot repair", StringComparison.OrdinalIgnoreCase) || line.Contains("Repairing", StringComparison.OrdinalIgnoreCase);
                if (!bad) continue;
                var m = nameRx.Match(line);
                var name = m.Success ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) : null;
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (!damaged.Contains(name, StringComparer.OrdinalIgnoreCase)) damaged.Add(name);
                if (line.Contains("Cannot repair", StringComparison.OrdinalIgnoreCase) && !unrepaired.Contains(name, StringComparer.OrdinalIgnoreCase))
                    unrepaired.Add(name);
            }
        }
        catch { /* журнал недоступен — итог по коду выхода */ }
        return (damaged, unrepaired);
    }

    /// <summary>
    /// Проверка системных файлов: сначала только проверка (без изменений), затем в этом же окне —
    /// список повреждённых компонентов и выбор: восстановить систему или закрыть.
    /// </summary>
    public async Task SystemFilesAsync()
    {
        if (Ov.IsBusy) return;
        var title = L.T("Проверка системных файлов");
        Ov.Begin(title, 780);
        if (!SelfManager.IsAdministrator)
        {
            Ov.Log(LogKind.Warning, L.T("Проверка системных файлов требует прав администратора."));
            await Ov.FinishAsync(false, L.T("Запустите FullUtilities от имени администратора и повторите проверку"));
            return;
        }
        Ov.SetLogVisible(false);
        AppLog.Info("repair.start", title);
        using var cts = new CancellationTokenSource();
        Ov.SetCancel(L.T("Прервать"), cts.Cancel);

        // 1. Проверка без изменений
        var started = DateTime.Now.AddSeconds(-5);
        Ov.SetStatus(L.T("Проверка целостности системных файлов Windows… Это может занять 10–20 минут."));
        var (code, lines) = await RunCollectAsync("sfc.exe", "/verifyonly", Encoding.Unicode,
            p => Ov.SetStatus(L.F("Проверка системных файлов: {0}", p)), cts.Token);
        Ov.ClearCancel();
        if (code is null)
        {
            Ov.SetLogVisible(true);
            await Ov.FinishAsync(false, cts.IsCancellationRequested ? L.T("Проверка прервана") : L.T("Не удалось запустить проверку системных файлов"));
            return;
        }

        var (damaged, _) = ReadCbsLog(started);
        Ov.ClearLog();
        Ov.SetLogVisible(true);
        if (damaged.Count == 0 && code == 0)
        {
            Ov.Log(LogKind.Success, L.T("Нарушений целостности системных файлов не обнаружено"));
            AppLog.Info("repair.done", L.F("{0}: нарушений нет", title));
            await Ov.FinishAsync(true, L.T("Системные файлы Windows в порядке"));
            return;
        }

        foreach (var d in damaged) Ov.Log(LogKind.Error, L.F("Повреждён или изменён: {0}", d));
        if (damaged.Count == 0)
            foreach (var l in lines.TakeLast(4)) Ov.Log(LogKind.Warning, l);

        var message = damaged.Count > 0
            ? L.F("Найдено повреждённых или изменённых системных компонентов: {0}. Восстановить их из резервной копии Windows?", damaged.Count)
            : L.T("Проверка обнаружила нарушения целостности системных файлов. Восстановить систему?");
        if (!await Ov.AskAsync(message, L.T("Восстановить систему"), L.T("Закрыть без восстановления")))
        {
            AppLog.Warn("repair.done", L.F("{0}: найдено {1}, восстановление отменено", title, damaged.Count));
            Ov.Hide();
            return;
        }

        // 2. Восстановление: SFC, при необходимости — DISM и повторный SFC
        using var cts2 = new CancellationTokenSource();
        Ov.SetCancel(L.T("Прервать"), cts2.Cancel);
        Ov.SetLogVisible(false);
        var repairStart = DateTime.Now.AddSeconds(-5);
        Ov.SetStatus(L.T("Восстановление системных файлов…"));
        var (code2, _) = await RunCollectAsync("sfc.exe", "/scannow", Encoding.Unicode, p => Ov.SetStatus(L.F("Восстановление системных файлов: {0}", p)), cts2.Token);
        var (_, unrepaired) = ReadCbsLog(repairStart);

        if (code2 is not null && (unrepaired.Count > 0 || code2 != 0) && !cts2.IsCancellationRequested)
        {
            Ov.SetStatus(L.T("Восстановление хранилища компонентов Windows (DISM)… Нужен интернет, это может занять до 40 минут."));
            await RunCollectAsync("dism.exe", "/Online /Cleanup-Image /RestoreHealth", ProcessRunner.OemEncoding,
                p => Ov.SetStatus(L.F("Восстановление образа Windows: {0}", p)), cts2.Token);
            if (!cts2.IsCancellationRequested)
            {
                repairStart = DateTime.Now.AddSeconds(-5);
                Ov.SetStatus(L.T("Повторное восстановление системных файлов…"));
                (code2, _) = await RunCollectAsync("sfc.exe", "/scannow", Encoding.Unicode, p => Ov.SetStatus(L.F("Восстановление системных файлов: {0}", p)), cts2.Token);
                (_, unrepaired) = ReadCbsLog(repairStart);
            }
        }
        Ov.ClearCancel();
        Ov.ClearLog();
        Ov.SetLogVisible(true);

        if (cts2.IsCancellationRequested || code2 is null)
        {
            await Ov.FinishAsync(false, L.T("Восстановление прервано"));
            return;
        }
        foreach (var d in damaged.Where(d => !unrepaired.Contains(d, StringComparer.OrdinalIgnoreCase)))
            Ov.Log(LogKind.Success, L.F("Восстановлено: {0}", d));
        foreach (var d in unrepaired) Ov.Log(LogKind.Error, L.F("Не удалось восстановить: {0}", d));

        AppLog.Write(unrepaired.Count == 0 ? LogLevel.Info : LogLevel.Warning, "repair.done", L.F("{0}: восстановлено {1}, не удалось {2}", title, damaged.Count - unrepaired.Count, unrepaired.Count));
        if (unrepaired.Count == 0)
            await Ov.FinishAsync(true, L.T("Системные файлы восстановлены. Перезагрузите компьютер, чтобы изменения вступили в силу."));
        else
            await Ov.FinishAsync(false, L.T("Часть файлов восстановить не удалось. Подключите интернет и запустите «Восстановление образа Windows», либо выполните переустановку Windows с сохранением файлов (обновление на месте)."));
    }

    public async Task WindowsImageAsync()
    {
        if (Ov.IsBusy) return;
        var title = L.T("Восстановление образа Windows");
        Ov.Begin(title, 780);
        Ov.SetLogVisible(false);
        AppLog.Info("repair.start", title);
        using var cts = new CancellationTokenSource();
        Ov.SetCancel(L.T("Прервать"), cts.Cancel);
        Ov.SetStatus(L.T("Проверка и восстановление хранилища компонентов Windows… Нужен интернет."));
        var (code, lines) = await RunCollectAsync("dism.exe", "/Online /Cleanup-Image /RestoreHealth", ProcessRunner.OemEncoding,
            p => Ov.SetStatus(L.F("Восстановление образа Windows: {0}", p)), cts.Token);
        Ov.ClearCancel();
        Ov.ClearLog();
        Ov.SetLogVisible(true);
        foreach (var l in lines.TakeLast(5)) Ov.Log(code == 0 ? LogKind.Info : LogKind.Warning, l);
        AppLog.Write(code == 0 ? LogLevel.Info : LogLevel.Warning, "repair.done", L.F("{0}: код {1}", title, code));
        if (code is null) await Ov.FinishAsync(false, cts.IsCancellationRequested ? L.T("Операция прервана") : L.T("Не удалось запустить средство Windows"));
        else if (code == 0) await Ov.FinishAsync(true, L.T("Образ Windows проверен и восстановлен. Теперь можно повторить проверку системных файлов."));
        else await Ov.FinishAsync(false, L.F("DISM завершился с кодом {0}. Проверьте подключение к интернету и повторите.", code));
    }

    /// <summary>Проверка дисков: выбор дисков (включая флешки и внешние), проверка, итог и исправление в этом же окне.</summary>
    public async Task DiskCheckAsync()
    {
        if (Ov.IsBusy) return;
        var title = L.T("Проверка дисков на ошибки");
        var systemRoot = Path.GetPathRoot(Environment.SystemDirectory)!;
        string[] supported = ["NTFS", "ReFS", "FAT32", "FAT", "exFAT"];
        var drives = DriveInfo.GetDrives().Where(d =>
        {
            try { return d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable && supported.Contains(d.DriveFormat, StringComparer.OrdinalIgnoreCase); }
            catch { return false; }
        }).ToList();

        Ov.Begin(title, 780);
        if (!SelfManager.IsAdministrator)
        {
            Ov.Log(LogKind.Warning, L.T("Проверка дисков требует прав администратора."));
            await Ov.FinishAsync(false, L.T("Запустите FullUtilities от имени администратора и повторите проверку"));
            return;
        }
        if (drives.Count == 0) { await Ov.FinishAsync(false, L.T("Нет дисков, которые можно проверить")); return; }

        var items = drives.Select(d =>
        {
            var letter = d.Name.TrimEnd('\\');
            var kind = d.DriveType == DriveType.Removable ? L.T("съёмный носитель") : L.T("локальный диск");
            var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "" : $" «{d.VolumeLabel}»";
            var sys = d.Name.Equals(systemRoot, StringComparison.OrdinalIgnoreCase) ? L.T(" · системный") : "";
            return new ChoiceItem { Glyph = d.DriveType == DriveType.Removable ? "\uE88E" : "\uEDA2", Text = $"{letter}{label} — {kind} · {d.DriveFormat} · {Format.Size(d.TotalSize)}{sys}", Tag = d };
        }).ToList();

        var chosen = await Ov.ChooseAsync(L.T("Выберите диски для проверки (можно все сразу). Проверка выполняется без перезагрузки и ничего не меняет на диске:"),
            items, L.T("Проверить выбранные"), L.T("Отмена"), danger: false);
        if (chosen is null || chosen.Count == 0) { Ov.Hide(); return; }

        AppLog.Info("repair.start", $"{title}: {string.Join(", ", chosen.Select(c => ((DriveInfo)c.Tag!).Name))}");
        Ov.SetLogVisible(false);
        using var cts = new CancellationTokenSource();
        Ov.SetCancel(L.T("Прервать"), cts.Cancel);

        var results = new List<(DriveInfo Drive, int? Code, List<string> Lines)>();
        var index = 0;
        foreach (var c in chosen)
        {
            if (cts.IsCancellationRequested) break;
            var d = (DriveInfo)c.Tag!;
            var letter = d.Name.TrimEnd('\\');
            index++;
            Ov.SetStatus(L.F("Проверка диска {0} ({1} из {2})…", letter, index, chosen.Count));
            var args = d.DriveFormat is "NTFS" or "ReFS" ? $"{letter} /scan" : letter;
            var (code, lines) = await RunCollectAsync("chkdsk.exe", args, ProcessRunner.AnsiEncoding,
                p => Ov.SetStatus(L.F("Диск {0} ({1} из {2}): {3}", letter, index, chosen.Count, p)), cts.Token);
            results.Add((d, code, lines));
        }
        Ov.ClearCancel();
        Ov.SetStatus(L.T("Проверка завершена"));

        // Итог в этом же окне
        Ov.ClearLog();
        Ov.SetLogVisible(true);
        var withErrors = new List<DriveInfo>();
        foreach (var (d, code, lines) in results)
        {
            var letter = d.Name.TrimEnd('\\');
            switch (code)
            {
                case 0:
                    Ov.Log(LogKind.Success, L.F("Диск {0} — ошибок не найдено", letter));
                    break;
                case 1 or 2:
                    Ov.Log(LogKind.Success, L.F("Диск {0} — в порядке (выполнена служебная очистка)", letter));
                    break;
                case null:
                    Ov.Log(LogKind.Warning, L.F("Диск {0} — проверка прервана", letter));
                    break;
                default:
                    withErrors.Add(d);
                    Ov.Log(LogKind.Error, L.F("Диск {0} — обнаружены ошибки файловой системы или диск не удалось проверить", letter));
                    foreach (var l in lines.Where(l => l.Length > 3).TakeLast(3)) Ov.Log(LogKind.Info, "    " + l);
                    break;
            }
        }
        AppLog.Write(withErrors.Count > 0 ? LogLevel.Warning : LogLevel.Info, "repair.done", L.F("{0}: проверено {1}, с ошибками {2}", title, results.Count, withErrors.Count));

        if (withErrors.Count == 0)
        {
            await Ov.FinishAsync(true, cts.IsCancellationRequested ? L.T("Проверка прервана") : L.T("Ошибок на дисках не найдено"), warning: cts.IsCancellationRequested);
            return;
        }

        var hasSystem = withErrors.Any(d => d.Name.Equals(systemRoot, StringComparison.OrdinalIgnoreCase));
        var fixMessage = L.F("Ошибки найдены на дисках: {0}. Исправить их?", string.Join(", ", withErrors.Select(d => d.Name.TrimEnd('\\')))) +
                         (hasSystem ? L.T(" Системный диск будет исправлен при следующей перезагрузке компьютера.") : "") +
                         L.T(" Перед исправлением закройте программы и файлы, открытые с этих дисков.");
        if (!await Ov.AskAsync(fixMessage, L.T("Исправить"), L.T("Закрыть")))
        {
            Ov.Hide();
            return;
        }

        Ov.SetLogVisible(false);
        var fixResults = new List<(string Letter, bool Ok, string Text)>();
        foreach (var d in withErrors)
        {
            var letter = d.Name.TrimEnd('\\');
            if (d.Name.Equals(systemRoot, StringComparison.OrdinalIgnoreCase))
            {
                // Системный диск занят Windows — помечаем для проверки при загрузке (autochk)
                var r = await ProcessRunner.CaptureAsync("fsutil.exe", ["dirty", "set", letter], TimeSpan.FromSeconds(30));
                fixResults.Add((letter, r?.ExitCode == 0, r?.ExitCode == 0
                    ? L.F("Диск {0} — исправление запланировано, перезагрузите компьютер", letter)
                    : L.F("Диск {0} — не удалось запланировать исправление. Выполните в CMD от имени администратора: chkdsk {0} /f и перезагрузите компьютер.", letter)));
                continue;
            }
            Ov.SetStatus(L.F("Исправление диска {0}…", letter));
            var (code, _) = await RunCollectAsync("chkdsk.exe", $"{letter} /f /x", ProcessRunner.AnsiEncoding, p => Ov.SetStatus(L.F("Исправление диска {0}: {1}", letter, p)), CancellationToken.None);
            fixResults.Add((letter, code is 0 or 1, code is 0 or 1
                ? L.F("Диск {0} — ошибки исправлены", letter)
                : L.F("Диск {0} — исправить не удалось. Закройте программы, использующие диск, и повторите, либо выполните в CMD: chkdsk {0} /f", letter)));
        }

        Ov.ClearLog();
        Ov.SetLogVisible(true);
        foreach (var (_, ok, text) in fixResults) Ov.Log(ok ? LogKind.Success : LogKind.Error, text);
        AppLog.Info("repair.done", L.F("{0}: исправление — {1}", title, string.Join("; ", fixResults.Select(f => f.Text))));
        await Ov.FinishAsync(fixResults.All(f => f.Ok), fixResults.All(f => f.Ok) ? L.T("Исправление выполнено") : L.T("Не все диски удалось исправить — инструкции в списке выше"));
    }

    // ---------------- Корзина ----------------

    public async Task RecycleBinAsync()
    {
        if (Ov.IsBusy) return;
        Ov.Begin(L.T("Восстановление удалённых файлов"));
        Ov.SetStatus(L.T("Чтение содержимого Корзины…"));

        var type = Type.GetTypeFromProgID("Shell.Application");
        if (type is null) { await Ov.FinishAsync(false, L.T("Оболочка Windows недоступна")); return; }
        dynamic shell = Activator.CreateInstance(type)!;
        var items = new List<(object Item, string Text)>();
        try
        {
            dynamic bin = shell.NameSpace(10); // Корзина
            foreach (dynamic item in bin.Items())
            {
                string name = item.Name;
                string from = "";
                string when = "";
                long size = 0;
                try { from = Convert.ToString(item.ExtendedProperty("System.Recycle.DeletedFrom")) ?? ""; } catch { }
                try { if (item.ExtendedProperty("System.Recycle.DateDeleted") is DateTime d) when = d.ToString("dd.MM.yyyy HH:mm"); } catch { }
                try { size = Convert.ToInt64(item.Size); } catch { }
                items.Add((item, L.F("{0}  ·  {1}  ·  удалён {2}  ·  {3}", name, from, when, Format.Size(size))));
            }
        }
        catch (Exception ex) { Ov.Log(LogKind.Error, ex.Message); }

        if (items.Count == 0)
        {
            Ov.Log(LogKind.Info, L.T("Корзина пуста. Файлы, удалённые мимо Корзины (Shift+Delete), стандартными средствами Windows не восстанавливаются."));
            await Ov.FinishAsync(true, L.T("Восстанавливать нечего"));
            return;
        }

        var chosen = await Ov.ChooseAsync(L.F("Файлов в Корзине: {0}. Отметьте, какие вернуть на прежнее место:", items.Count),
            items.Select(i => new ChoiceItem { Glyph = "", Text = i.Text, Tag = i.Item, IsChecked = false }),
            L.T("Восстановить выбранное"), L.T("Отмена"));
        if (chosen is null || chosen.Count == 0)
        {
            await Ov.FinishAsync(true, L.T("Ничего не восстановлено"), warning: true);
            return;
        }

        var restored = 0;
        foreach (var c in chosen)
        {
            try
            {
                ((dynamic)c.Tag!).InvokeVerb("undelete");
                restored++;
                Ov.Log(LogKind.Success, L.F("Восстановлено: {0}", c.Text));
                AppLog.Info("repair.restore", L.F("Восстановлен из Корзины: {0}", c.Text));
            }
            catch (Exception ex) { Ov.Log(LogKind.Error, $"{c.Text} — {ex.Message}"); }
        }
        await Ov.FinishAsync(restored > 0, L.F("Восстановлено файлов: {0} из {1}", restored, chosen.Count));
    }

    // ---------------- Неработающие ярлыки ----------------

    public async Task BrokenShortcutsAsync()
    {
        if (Ov.IsBusy) return;
        Ov.Begin(L.T("Поиск неработающих ярлыков"));
        Ov.SetStatus(L.T("Проверка рабочего стола и меню «Пуск»…"));

        var broken = await Task.Run(() =>
        {
            var list = new List<(string Lnk, string Target)>();
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t is null) return list;
            dynamic shell = Activator.CreateInstance(t)!;
            try
            {
                var roots = new[]
                {
                    (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), false),
                    (Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), false),
                    (Environment.GetFolderPath(Environment.SpecialFolder.Programs), true),
                    (Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), true),
                };
                foreach (var (dir, recursive) in roots)
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (var lnk in Directory.EnumerateFiles(dir, "*.lnk", new EnumerationOptions { RecurseSubdirectories = recursive, IgnoreInaccessible = true }))
                    {
                        string? target = ShellHelper.ResolveShortcut(shell, lnk);
                        if (string.IsNullOrWhiteSpace(target) || target.Contains("://")) continue; // особые ярлыки и ссылки
                        target = Environment.ExpandEnvironmentVariables(target);
                        if (!File.Exists(target) && !Directory.Exists(target)) list.Add((lnk, target));
                    }
                }
            }
            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
            return list;
        });

        if (broken.Count == 0)
        {
            Ov.Log(LogKind.Success, L.T("Все ярлыки рабочие"));
            await Ov.FinishAsync(true, L.T("Неработающих ярлыков не найдено"));
            return;
        }

        var chosen = await Ov.ChooseAsync(L.F("Найдено неработающих ярлыков: {0}. Отмеченные будут удалены:", broken.Count),
            broken.Select(b => new ChoiceItem { Glyph = "", Text = L.F("{0}\n→ {1} (не найден)", b.Lnk, b.Target), Tag = b.Lnk }),
            L.T("Удалить выбранные"), L.T("Отмена"));
        if (chosen is null || chosen.Count == 0)
        {
            await Ov.FinishAsync(true, L.T("Ярлыки оставлены"), warning: true);
            return;
        }
        var removed = chosen.Count(c => Cleaner.DeleteFile((string)c.Tag!, Ov) == CleanResult.Deleted);
        AppLog.Info("repair.done", L.F("Удалено неработающих ярлыков: {0}", removed));
        await Ov.FinishAsync(true, L.F("Удалено ярлыков: {0}", removed));
    }

    // ---------------- Целостность игр и программ ----------------

    private static readonly HashSet<string> PeExtensions = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".dll", ".sys", ".ocx", ".scr" };
    private static readonly HashSet<string> ZipExtensions = new(StringComparer.OrdinalIgnoreCase) { ".zip", ".jar", ".apk", ".pk3", ".pk4", ".nupkg" };

    public async Task FolderIntegrityAsync()
    {
        if (Ov.IsBusy) return;
        var dlg = new OpenFolderDialog { Title = L.T("Выберите папку игры или программы для проверки") };
        if (dlg.ShowDialog(host.Window) != true) return;
        var root = dlg.FolderName;

        Ov.Begin(L.T("Проверка целостности игр и программ"), 780);
        Ov.Log(LogKind.Info, L.F("Папка: {0}", root));
        AppLog.Info("repair.start", L.F("Проверка целостности: {0}", root));
        using var cts = new CancellationTokenSource();
        Ov.SetCancel(L.T("Прервать"), cts.Cancel);

        int files = 0, problems = 0, skipped = 0;
        long bytes = 0;
        var watch = Stopwatch.StartNew();
        await Task.Run(() =>
        {
            var buffer = new byte[1 << 20];
            foreach (var file in Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                if (cts.IsCancellationRequested) break;
                files++;
                if (files % 50 == 0) Ov.SetStatus(L.F("Проверено файлов: {0} · {1} · {2}", files, Format.Size(bytes), Path.GetFileName(file)));
                string? problem = null;
                try
                {
                    var info = new FileInfo(file);
                    var ext = info.Extension;
                    if (info.Length == 0 && PeExtensions.Contains(ext)) problem = L.T("пустой исполняемый файл");
                    else
                    {
                        // Полное чтение: ошибка чтения означает повреждение файла или сектора диска
                        using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, FileOptions.SequentialScan))
                        {
                            int n;
                            while ((n = fs.Read(buffer, 0, buffer.Length)) > 0) bytes += n;
                        }
                        if (PeExtensions.Contains(ext) && !IsValidPe(file)) problem = L.T("повреждён заголовок исполняемого файла");
                        else if (ZipExtensions.Contains(ext)) problem = CheckZip(file);
                    }
                }
                catch (UnauthorizedAccessException) { skipped++; }
                catch (IOException ex) when (ex.HResult is unchecked((int)0x80070017) or unchecked((int)0x80070570) or unchecked((int)0x8007045D))
                {
                    problem = L.T("файл не читается — повреждены данные или сектор диска");
                }
                catch (IOException) { skipped++; } // файл занят другой программой

                if (problem is not null)
                {
                    problems++;
                    Ov.Log(LogKind.Error, $"{file} — {problem}");
                }
            }
        }, CancellationToken.None);

        var time = watch.Elapsed.ToString(@"mm\:ss");
        if (skipped > 0) Ov.Log(LogKind.Warning, L.F("Пропущено файлов (заняты или нет доступа): {0}", skipped));
        AppLog.Write(problems > 0 ? LogLevel.Warning : LogLevel.Info, "repair.done", L.F("Проверка целостности {0}: файлов {1}, проблем {2}", root, files, problems));
        if (cts.IsCancellationRequested)
            await Ov.FinishAsync(true, L.F("Проверка прервана · проверено файлов: {0}", files), warning: true);
        else if (problems > 0)
            await Ov.FinishAsync(false, L.F("Найдено повреждённых файлов: {0} из {1}. Переустановите программу или проверьте файлы игры через её лаунчер (Steam, Epic и т.п.).", problems, files));
        else
            await Ov.FinishAsync(true, L.F("Повреждений не найдено · файлов: {0}, {1} · {2}", files, Format.Size(bytes), time));
    }

    private static bool IsValidPe(string file)
    {
        try
        {
            using var fs = File.OpenRead(file);
            using var br = new BinaryReader(fs);
            if (fs.Length < 64 || br.ReadUInt16() != 0x5A4D) return false; // «MZ»
            fs.Position = 0x3C;
            var peOffset = br.ReadInt32();
            if (peOffset <= 0 || peOffset > fs.Length - 4) return false;
            fs.Position = peOffset;
            return br.ReadUInt32() == 0x00004550; // «PE\0\0»
        }
        catch { return true; } // нечитаемость уже обработана выше
    }

    private static string? CheckZip(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            var buffer = new byte[81920];
            foreach (var entry in zip.Entries)
            {
                using var s = entry.Open();
                while (s.Read(buffer, 0, buffer.Length) > 0) { }
            }
            return null;
        }
        catch (InvalidDataException) { return L.T("повреждённый архив"); }
        catch { return null; }
    }

    // ---------------- Интерфейс и устройства ----------------

    public async Task InterfaceAsync()
    {
        if (Ov.IsBusy) return;
        Ov.Begin(L.T("Неисправности интерфейса и устройств"), 760);
        Ov.SetStatus(L.T("Поиск устройств с ошибками…"));

        const string script = """
            $list = @(Get-CimInstance Win32_PnPEntity | Where-Object { $_.ConfigManagerErrorCode -ne 0 } |
              Select-Object Name, ConfigManagerErrorCode, PNPClass)
            ConvertTo-Json -InputObject $list -Compress
            """;
        var devices = (await PowerShellRunner.RunJsonAsync(script, TimeSpan.FromSeconds(60))).AsArray().ToList();
        if (devices.Count == 0) Ov.Log(LogKind.Success, L.T("Устройств с ошибками не найдено"));
        foreach (var d in devices)
            Ov.Log(LogKind.Warning, L.F("{0} — {1}", d.Str("Name") ?? L.T("Неизвестное устройство"), DeviceError(d.Int("ConfigManagerErrorCode"))));

        var explorer = Process.GetProcessesByName("explorer").Length > 0;
        Ov.Log(explorer ? LogKind.Success : LogKind.Error, explorer ? L.T("Проводник (панель задач и рабочий стол) работает") : L.T("Проводник не запущен — панель задач и рабочий стол недоступны"));

        var fixes = new List<ChoiceItem>
        {
            new() { Glyph = "", Text = L.T("Перезапустить Проводник — помогает, если зависла панель задач, меню «Пуск» или рабочий стол"), Tag = "explorer", IsChecked = !explorer },
            new() { Glyph = "", Text = L.T("Сбросить кэш значков и эскизов — если вместо значков пустые квадраты или старые картинки"), Tag = "icons", IsChecked = false },
        };
        if (devices.Count > 0)
            fixes.Add(new ChoiceItem { Glyph = "", Text = L.T("Открыть «Диспетчер устройств», чтобы обновить или переустановить драйверы"), Tag = "devmgmt", IsChecked = true });

        var chosen = await Ov.ChooseAsync(L.T("Выберите исправления (экран может моргнуть при перезапуске Проводника):"), fixes, L.T("Применить"), L.T("Закрыть"));
        if (chosen is null || chosen.Count == 0)
        {
            await Ov.FinishAsync(true, devices.Count > 0 ? L.F("Устройств с ошибками: {0}", devices.Count) : L.T("Диагностика завершена"), warning: devices.Count > 0);
            return;
        }

        var tags = chosen.Select(c => (string)c.Tag!).ToHashSet();
        if (tags.Contains("icons") || tags.Contains("explorer"))
        {
            Ov.SetStatus(L.T("Перезапуск Проводника…"));
            await Task.Run(() => RestartExplorer(resetIcons: tags.Contains("icons")));
            Ov.Log(LogKind.Success, tags.Contains("icons") ? L.T("Кэш значков и эскизов сброшен, Проводник перезапущен") : L.T("Проводник перезапущен"));
        }
        if (tags.Contains("devmgmt"))
        {
            try { Process.Start(new ProcessStartInfo("devmgmt.msc") { UseShellExecute = true }); } catch { }
        }
        AppLog.Info("repair.done", L.F("Исправления интерфейса: {0}", string.Join(", ", tags)));
        await Ov.FinishAsync(true, L.T("Исправления применены"));
    }

    private static void RestartExplorer(bool resetIcons)
    {
        foreach (var p in Process.GetProcessesByName("explorer")) { try { p.Kill(); p.WaitForExit(5000); } catch { } }
        if (resetIcons)
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var files = new List<string> { Path.Combine(local, "IconCache.db") };
            var explorerDir = Path.Combine(local, "Microsoft", "Windows", "Explorer");
            if (Directory.Exists(explorerDir))
                files.AddRange(Directory.GetFiles(explorerDir, "iconcache_*.db").Concat(Directory.GetFiles(explorerDir, "thumbcache_*.db")));
            foreach (var f in files) { try { if (File.Exists(f)) File.Delete(f); } catch { } }
        }
        // Windows сам перезапускает оболочку; если этого не произошло — запускаем вручную
        for (var i = 0; i < 20; i++)
        {
            Thread.Sleep(500);
            if (Process.GetProcessesByName("explorer").Length > 0) return;
        }
        try { Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true }); } catch { }
    }

    private static string DeviceError(int code) => code switch
    {
        1 => L.T("устройство не настроено"),
        3 => L.T("драйвер повреждён или не хватает ресурсов"),
        10 => L.T("устройство не может запуститься"),
        12 => L.T("конфликт ресурсов"),
        18 or 28 => L.T("драйверы не установлены"),
        19 => L.T("ошибка настроек в реестре"),
        21 or 47 => L.T("устройство отключается"),
        22 => L.T("устройство отключено"),
        24 => L.T("устройство отсутствует или работает неправильно"),
        31 => L.T("драйвер не загружается"),
        39 => L.T("драйвер повреждён или отсутствует"),
        43 => L.T("устройство сообщило о сбое"),
        45 => L.T("устройство сейчас не подключено"),
        52 => L.T("драйвер не прошёл проверку цифровой подписи"),
        _ => L.F("код ошибки {0}", code),
    };

    // ---------------- Сеть ----------------

    public async Task NetworkAsync()
    {
        if (Ov.IsBusy) return;
        var ok = await Ov.ConfirmAsync(L.T("Сбросить сетевые настройки?"),
            L.T("Будут очищены кэш DNS, каталог Winsock и настройки протокола TCP/IP. Сохранённые Wi-Fi сети останутся. После сброса нужно перезагрузить компьютер."),
            L.T("Сбросить"));
        if (!ok) return;

        Ov.Begin(L.T("Исправление сети"), 760);
        AppLog.Info("repair.start", L.T("Исправление сети"));
        var steps = new (string File, string Args, string Title)[]
        {
            ("ipconfig.exe", "/flushdns", L.T("Очистка кэша DNS")),
            ("netsh.exe", "winsock reset", L.T("Сброс каталога Winsock")),
            ("netsh.exe", "int ip reset", L.T("Сброс протокола TCP/IP")),
        };
        var failed = 0;
        foreach (var (file, args, title) in steps)
        {
            Ov.SetStatus(title);
            Ov.Log(LogKind.Info, $"{title}: {file} {args}");
            var code = await ProcessRunner.StreamAsync(file, args, file == "netsh.exe" ? Encoding.UTF8 : ProcessRunner.OemEncoding, (line, _) => Ov.Log(LogKind.Info, line), CancellationToken.None);
            if (code != 0) failed++;
            Ov.Log(code == 0 ? LogKind.Success : LogKind.Warning, code == 0 ? L.F("{0}: готово", title) : L.F("{0}: код {1}", title, code));
        }
        AppLog.Info("repair.done", L.F("Исправление сети завершено, ошибок: {0}", failed));
        await Ov.FinishAsync(failed == 0, L.T("Сетевые настройки сброшены. Перезагрузите компьютер, чтобы изменения вступили в силу."), warning: failed > 0);
    }

    // ---------------- Временные файлы ----------------

    public async Task TempCleanupAsync()
    {
        if (Ov.IsBusy) return;
        var dirs = new[]
        {
            Path.GetTempPath(),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"),
        }.Select(d => d.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).ToList();

        Ov.Begin(L.T("Очистка временных файлов"));
        Ov.SetStatus(L.T("Подсчёт размера…"));
        var total = await Task.Run(() => dirs.Sum(d => Cleaner.DirectorySize(d)));
        Ov.Log(LogKind.Info, L.F("Временные файлы: {0} в папках {1}", Format.Size(total), string.Join(", ", dirs)));

        var ok = await Ov.AskAsync(L.F("Удалить временные файлы ({0})? Файлы, которые сейчас используются программами, и созданные за последний час будут пропущены.", Format.Size(total)),
            L.T("Очистить"), L.T("Отмена"));
        if (!ok) { await Ov.FinishAsync(true, L.T("Очистка отменена"), warning: true); return; }

        Ov.SetStatus(L.T("Удаление…"));
        var freed = await Task.Run(() =>
        {
            long done = 0;
            var cutoff = DateTime.Now.AddHours(-1);
            foreach (var dir in dirs)
            {
                foreach (var f in SafeFiles(dir))
                {
                    try
                    {
                        var info = new FileInfo(f);
                        if (info.LastWriteTime > cutoff) continue;
                        var len = info.Length;
                        info.Attributes = FileAttributes.Normal;
                        info.Delete();
                        done += len;
                    }
                    catch { }
                }
                foreach (var d in SafeDirs(dir).OrderByDescending(d => d.Length))
                {
                    try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
                }
            }
            return done;
        });
        AppLog.Info("repair.done", L.F("Очистка временных файлов: освобождено {0}", Format.Size(freed)));
        await Ov.FinishAsync(true, L.F("Освобождено {0}", Format.Size(freed)));
    }

    private static IEnumerable<string> SafeFiles(string dir)
    {
        try { return Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).ToList(); }
        catch { return []; }
    }

    private static IEnumerable<string> SafeDirs(string dir)
    {
        try { return Directory.EnumerateDirectories(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).ToList(); }
        catch { return []; }
    }
}

# Установщик FullUtilities 3.0.0

Установщик и локальная сборка содержат все разделы FullUtilities 3.0.0. Для запуска без установки используйте `App\FullUtilities.exe` с .NET 10 Desktop Runtime.

Установщик — это сама программа, собранная одним файлом со встроенным .NET. Если exe называется
`...Setup...` (или запущен с ключом `--setup`), он показывает мастер установки (`Setup/SetupWindow.cs`).

Команду сборки выполняйте из корня проекта.

```powershell
powershell -ExecutionPolicy Bypass -File .\build-installer.ps1
```

Результат — `installer\Output\`:

- `FullUtilities-Setup-<версия>.exe` — установщик (~67 МБ), работает на любом ПК с Windows 10/11 x64 без установленного .NET;
- `FullUtilities-Setup-<версия>.zip` — тот же файл в архиве для отправки.

Что делает установка (`Setup/Installer.cs`): копирует себя в выбранную папку как `FullUtilities.exe`
(по умолчанию `C:\Program Files\FullUtilities`), регистрирует программу в «Приложениях» Windows
(`HKLM\...\Uninstall\FullUtilities`, удаление — `FullUtilities.exe --uninstall`), создаёт ярлыки
и сохраняет выбранный язык. Повторный запуск установщика новой версии обновляет программу с сохранением настроек.

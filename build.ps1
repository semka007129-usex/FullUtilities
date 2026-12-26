# Сборка FullUtilities в папку App\ (главный файл запуска: App\FullUtilities.exe)
#   powershell -ExecutionPolicy Bypass -File .\build.ps1            — сборка
#   powershell -ExecutionPolicy Bypass -File .\build.ps1 -Shortcut  — сборка + ярлык на рабочем столе
#   powershell -ExecutionPolicy Bypass -File .\build.ps1 -SelfContained — сборка со встроенным .NET (для распространения)
#   -Versioned оставляет основной EXE как есть и помещает сборку в App\<версия>\
param([switch]$Shortcut, [switch]$SelfContained, [switch]$Versioned)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

$proj = Join-Path $root 'src\FullUtilities\FullUtilities.csproj'


[xml]$csproj = Get-Content -LiteralPath $proj -Encoding UTF8
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
$out = if ($Versioned) { Join-Path $root "App\$version" } else { Join-Path $root "App" }
$publish = Join-Path $root ("src\FullUtilities\obj\app-publish-" + [Guid]::NewGuid().ToString("N"))
$sc = if ($SelfContained) { 'true' } else { 'false' }
dotnet publish $proj -c Release -r win-x64 --self-contained $sc -o $publish `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw 'Ошибка сборки' }

$exe = Join-Path $out 'FullUtilities.exe'
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item -LiteralPath (Join-Path $publish "FullUtilities.exe") -Destination $exe -Force
function New-Link($path) {
    $shell = New-Object -ComObject WScript.Shell
    $l = $shell.CreateShortcut($path)
    $l.TargetPath = $exe
    $l.WorkingDirectory = $out
    $l.IconLocation = "$exe,0"
    $l.Description = 'FullUtilities — многофункциональная утилита'
    $l.Save()
}
if ($Shortcut) { New-Link (Join-Path ([Environment]::GetFolderPath('Desktop')) 'FullUtilities.lnk') }

Write-Host "Готово: $exe" -ForegroundColor Green

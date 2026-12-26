# Сборка установщика FullUtilities (один файл со встроенным .NET — на другом ПК ничего доустанавливать не нужно)
#   powershell -ExecutionPolicy Bypass -File .\build-installer.ps1
# Результат: installer\Output\FullUtilities-Setup-<версия>.exe и .zip рядом.
# Установщик — это сама программа: запущенная под именем «...Setup...», она показывает мастер установки.

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$proj = Join-Path $root 'src\FullUtilities\FullUtilities.csproj'
$publish = Join-Path $root ("src\FullUtilities\obj\setup-publish-" + [Guid]::NewGuid().ToString("N"))
$out = Join-Path $root 'installer\Output'

[xml]$csproj = Get-Content $proj -Encoding UTF8
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version

dotnet publish $proj -c Release -r win-x64 --self-contained true -o $publish `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:GenerateDocumentationFile=false
if ($LASTEXITCODE -ne 0) { throw 'Ошибка сборки' }

New-Item -ItemType Directory -Force $out | Out-Null
$setup = Join-Path $out "FullUtilities-Setup-$version.exe"
Copy-Item (Join-Path $publish 'FullUtilities.exe') $setup -Force

$zip = Join-Path $out "FullUtilities-Setup-$version.zip"
Compress-Archive -Path $setup -DestinationPath $zip -CompressionLevel Optimal -Force

$size = [math]::Round((Get-Item $setup).Length / 1MB, 1)
$zipSize = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Установщик: $setup ($size МБ)" -ForegroundColor Green
Write-Host "Архив для отправки: $zip ($zipSize МБ)" -ForegroundColor Green

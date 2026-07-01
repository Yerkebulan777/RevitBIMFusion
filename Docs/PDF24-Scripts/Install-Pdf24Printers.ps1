<#
Install-Pdf24Printers.ps1
Клонирует уже установленный принтер PDF24 в N отдельных очередей Windows,
каждая на своём PDF24-порте и своём registry-сервисе -> независимый
autosave-профиль на клон, задания не перезаписывают файл друг друга.

ВАЖНО: клоны создаются через pdf24-PrinterInstall.exe (родной установщик PDF24),
а не через Add-Printer с портом источника — Add-Printer -PortName $source.PortName
сажает все клоны на ОДИН и тот же \\.\pipe\PDFPrint, из-за чего PDF24 путает
их как одно и то же устройство и все задания пишут в один registry-профиль
"PDF" (HKCU:\Software\PDF24\Services\PDF). pdf24-PrinterInstall.exe addService
выделяет каждому принтеру свой порт + свой Services-ключ.

Требует: PDF24 уже установлен (стандартный принтер "PDF24" в системе).
Запуск: от администратора (создание принтера/порта требует прав админа).
#>

param(
    [int]$Count = 9,
    [string]$SourcePrinterName = "PDF24",
    [string]$BaseName = "PDF24",
    [string]$OutputDir = "$env:USERPROFILE\PDF24-ParallelTest\Output"
)

$ErrorActionPreference = "Stop"

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Error "Запусти PowerShell от администратора (установка принтера/порта требует прав admin)."
    exit 1
}

$installerCandidates = @(
    "$env:ProgramFiles\PDF24\pdf24-PrinterInstall.exe"
    "${env:ProgramFiles(x86)}\PDF24\pdf24-PrinterInstall.exe"
)
$installer = $installerCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $installer) {
    Write-Error "pdf24-PrinterInstall.exe не найден (искал в Program Files\PDF24). Сначала установи PDF24."
    exit 1
}

try {
    Get-Printer -Name $SourcePrinterName | Out-Null
} catch {
    Write-Error "Принтер '$SourcePrinterName' не найден. Сначала установи PDF24."
    exit 1
}

if (-not (Test-Path $OutputDir)) {
    New-Item -ItemType Directory -Path $OutputDir | Out-Null
}

$results = foreach ($i in 1..$Count) {
    $name = "$BaseName-$i"
    $existing = Get-Printer -Name $name -ErrorAction SilentlyContinue
    if ($existing) {
        [PSCustomObject]@{ Name = $name; Status = "Уже существует" }
        continue
    }
    try {
        # -serviceName делает имя Services-ключа предсказуемым (=$name),
        # иначе пришлось бы угадывать, как PDF24 назвал сервис сам.
        & $installer installPrinter -printerName $name -serviceName $name addService
        if ($LASTEXITCODE -ne 0) {
            throw "pdf24-PrinterInstall.exe вернул код $LASTEXITCODE"
        }

        $regPath = "HKCU:\Software\PDF24\Services\$name"
        if (-not (Test-Path $regPath)) {
            throw "Registry-ключ $regPath не создан — addService не сработал как ожидалось"
        }

        Set-ItemProperty -Path $regPath -Name "Handler" -Value "autoSave"
        Set-ItemProperty -Path $regPath -Name "AutoSaveDir" -Value $OutputDir
        Set-ItemProperty -Path $regPath -Name "AutoSaveShowProgress" -Value 0 -Type DWord
        Set-ItemProperty -Path $regPath -Name "AutoSaveOverwriteFile" -Value 1 -Type DWord
        Set-ItemProperty -Path $regPath -Name "AutoSaveUseFileChooser" -Value 0 -Type DWord
        Set-ItemProperty -Path $regPath -Name "AutoSaveOpenDir" -Value 0 -Type DWord
        # статичное имя на клон (не $fileName) -> файл всегда узнаваем по принтеру,
        # без коллизий между клонами при параллельном прогоне
        Set-ItemProperty -Path $regPath -Name "AutoSaveFilename" -Value $name

        [PSCustomObject]@{ Name = $name; Status = "Создан (порт+сервис свои, autosave -> $OutputDir\$name.pdf)" }
    } catch {
        [PSCustomObject]@{ Name = $name; Status = "Ошибка: $($_.Exception.Message)" }
    }
}

$results | Format-Table -AutoSize

Write-Host ""
Write-Host "Проверка (должны быть разные порты у каждого клона):"
Get-Printer | Where-Object { $_.Name -like "$BaseName-*" } | Format-Table Name, DriverName, PortName -AutoSize

Write-Host "Готово. Если PortName у клонов совпадает — addService не сработал, см. AGENTS/Guide.md."

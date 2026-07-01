<#
Uninstall-Pdf24Printers.ps1
Откат Install-Pdf24Printers.ps1: удаляет все клоны "$BaseName-N" (принтер +
порт + registry-сервис через pdf24-PrinterInstall.exe), оставляет исходный
"PDF24". Клоны ищутся по имени в системе (Get-Printer), а не по фиксированному
диапазону 1..N — иначе при расхождении -Count между install и uninstall
(например, ставили -Count 12, удаляют дефолтным -Count 9) лишние клоны
остались бы висеть неудалёнными.
#>

param(
    [string]$BaseName = "PDF24"
)

$ErrorActionPreference = "Stop"

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Error "Запусти PowerShell от администратора (удаление принтера/порта требует прав admin)."
    exit 1
}

$installerCandidates = @(
    "$env:ProgramFiles\PDF24\pdf24-PrinterInstall.exe"
    "${env:ProgramFiles(x86)}\PDF24\pdf24-PrinterInstall.exe"
)
$installer = $installerCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1

# deletePrinter снимает принтер, но порт-объект в реестре спулера иногда
# остаётся висеть ("занят") — spooler не отпускает handle сам, plain
# Remove-PrinterPort в этом случае молча падает (см. Guide.md).
function Remove-Pdf24OrphanPort {
    param([string]$PortName)
    if (-not $PortName) { return }
    try {
        Remove-PrinterPort -Name $PortName -ErrorAction Stop
    } catch {
        Write-Host "Порт '$PortName' занят — рестарт спулера, чтобы отпустить handle..."
        # Remove-PrinterPort сам ходит через службу спулера (WMI) — стоп без
        # обратного старта делает саму команду недоступной, а не свободной.
        Stop-Service -Name Spooler -Force
        Start-Service -Name Spooler
        try {
            Remove-PrinterPort -Name $PortName -ErrorAction Stop
        } catch {
            Write-Warning "Порт '$PortName' не удалился даже после рестарта спулера: $($_.Exception.Message)"
        }
    }
}

$pattern = "^$([regex]::Escape($BaseName))-\d+$"
$clones = Get-Printer | Where-Object { $_.Name -match $pattern } | Sort-Object Name
if (-not $clones) {
    Write-Host "Клонов '$BaseName-N' не найдено — нечего удалять."
}

$results = foreach ($existing in $clones) {
    $name = $existing.Name
    try {
        if ($installer) {
            # deletePrinter снимает и порт, и registry-сервис — то, что
            # addService создал при установке. Remove-Printer тут недостаточно,
            # он бы оставил порт/Services-ключ мусором.
            & $installer deletePrinter -printerName $name
            if ($LASTEXITCODE -ne 0) {
                throw "pdf24-PrinterInstall.exe вернул код $LASTEXITCODE"
            }
        } else {
            Remove-Printer -Name $name
        }

        $regPath = "HKCU:\Software\PDF24\Services\$name"
        if (Test-Path $regPath) {
            Remove-Item -Path $regPath -Recurse -Force
        }

        [PSCustomObject]@{ Name = $name; Status = "Удалён" }
    } catch {
        [PSCustomObject]@{ Name = $name; Status = "Ошибка: $($_.Exception.Message)" }
    }
}

$results | Format-Table -AutoSize

# deletePrinter не всегда чистит порт (проверено — на машине оставались
# \\.\pipe\PDFPrint-N без единого принтера). Метём все бесхозные PDFPrint-порты,
# не только те, что относились к удалённым сейчас клонам — заодно уберёт мусор
# от прошлых ручных экспериментов.
$usedPorts = Get-Printer | Select-Object -ExpandProperty PortName
$orphanPorts = Get-PrinterPort | Where-Object { $_.Name -like "\\.\pipe\PDFPrint*" -and $_.Name -notin $usedPorts }
foreach ($port in $orphanPorts) {
    Remove-Pdf24OrphanPort -PortName $port.Name
}

Write-Host ""
Write-Host "Готово. Оставшиеся принтеры:"
Get-Printer | Where-Object { $_.Name -like "$BaseName*" } | Format-Table Name, DriverName, PortName -AutoSize

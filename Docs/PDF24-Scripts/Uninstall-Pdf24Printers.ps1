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
    Write-Host "ОШИБКА: запусти от администратора (удаление принтера/порта требует прав admin). Двойной щелчок по Uninstall-Pdf24Printers.cmd запросит повышение сам." -ForegroundColor Red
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
$clones = @(Get-Printer | Where-Object { $_.Name -match $pattern } | Sort-Object Name)

Write-Host ""
if ($clones.Count -eq 0) {
    Write-Host "Клонов '$BaseName-N' не найдено — нечего удалять." -ForegroundColor Yellow
} else {
    Write-Host "Удаление $($clones.Count) клонов '$BaseName-N' (базовый '$BaseName' остаётся)."
}
Write-Host ""

$index = 0
$results = foreach ($existing in $clones) {
    $index++
    $name = $existing.Name
    Write-Host "[$index/$($clones.Count)] $name ... " -NoNewline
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

        $row = [PSCustomObject]@{ Name = $name; Status = "Удалён" }
    } catch {
        $row = [PSCustomObject]@{ Name = $name; Status = "Ошибка: $($_.Exception.Message)" }
    }
    $color = if ($row.Status -match 'Ошибка') { 'Red' } else { 'Green' }
    Write-Host $row.Status -ForegroundColor $color
    $row
}

if ($results) {
    Write-Host ""
    $results | Format-Table -AutoSize | Out-Host
}

# deletePrinter не всегда чистит порт (проверено — на машине оставались
# \\.\pipe\PDFPrint-N без единого принтера). Метём все бесхозные PDFPrint-порты,
# не только те, что относились к удалённым сейчас клонам — заодно уберёт мусор
# от прошлых ручных экспериментов.
$usedPorts = Get-Printer | Select-Object -ExpandProperty PortName
$orphanPorts = @(Get-PrinterPort | Where-Object { $_.Name -like "\\.\pipe\PDFPrint*" -and $_.Name -notin $usedPorts })
if ($orphanPorts.Count -gt 0) {
    Write-Host "Очистка бесхозных портов PDF24 ($($orphanPorts.Count))..."
}
foreach ($port in $orphanPorts) {
    Remove-Pdf24OrphanPort -PortName $port.Name
}

Write-Host ""
Write-Host "Оставшиеся принтеры:"
Get-Printer | Where-Object { $_.Name -like "$BaseName*" } | Format-Table Name, DriverName, PortName -AutoSize | Out-Host

$failed = @($results | Where-Object { $_.Status -match 'Ошибка' })
Write-Host ""
if ($failed.Count -gt 0) {
    Write-Host "НЕУДАЧА: не удалось удалить $($failed.Count) из $($clones.Count) клонов." -ForegroundColor Red
    exit 1
}

if ($clones.Count -eq 0) {
    Write-Host "УСПЕХ: клонов '$BaseName-N' не было; бесхозные порты очищены." -ForegroundColor Green
} else {
    Write-Host "УСПЕХ: удалено $($clones.Count) клонов." -ForegroundColor Green
}
exit 0

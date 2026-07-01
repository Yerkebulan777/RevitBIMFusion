<#
Uninstall-Pdf24Printers.ps1
Откат Install-Pdf24Printers.ps1: удаляет клоны PDF24-1..N (принтер + порт +
registry-сервис через pdf24-PrinterInstall.exe), оставляет исходный "PDF24".
#>

param(
    [int]$Count = 9,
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

$results = foreach ($i in 1..$Count) {
    $name = "$BaseName-$i"
    $existing = Get-Printer -Name $name -ErrorAction SilentlyContinue
    if (-not $existing) {
        [PSCustomObject]@{ Name = $name; Status = "Не найден (уже удалён)" }
        continue
    }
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

Write-Host ""
Write-Host "Готово. Оставшиеся принтеры:"
Get-Printer | Where-Object { $_.Name -like "$BaseName*" } | Format-Table Name, DriverName, PortName -AutoSize

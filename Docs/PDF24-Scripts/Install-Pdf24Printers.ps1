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
выделяет каждому принтеру свой порт, но Services-ключ (HKCU) реально НЕ
записывает (проверено — addService no-op со стороны registry в этой сборке
PDF24) — скрипт пишет ключ сам и перезапускает резидент pdf24.exe в конце.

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

function Exit-WithError {
    param([string]$Message)
    Write-Host "ОШИБКА: $Message" -ForegroundColor Red
    exit 1
}

$bindingValidator = Join-Path $PSScriptRoot "Test-Pdf24PrinterBinding.ps1"
if (-not (Test-Path -LiteralPath $bindingValidator)) {
    Exit-WithError "Не найден проверяющий скрипт '$bindingValidator'."
}

# PowerShell "1..0" даёт 2 элемента (1, 0), не пустоту -> без guard'а
# -Count 0/отрицательный создал бы мусорные клоны вместо нуля.
if ($Count -le 0) {
    Exit-WithError "-Count должен быть > 0 (получено: $Count)."
}

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Exit-WithError "Запусти от администратора (установка принтера/порта требует прав admin). Двойной щелчок по Install-Pdf24Printers.cmd запросит повышение сам."
}

$installerCandidates = @(
    "$env:ProgramFiles\PDF24\pdf24-PrinterInstall.exe"
    "${env:ProgramFiles(x86)}\PDF24\pdf24-PrinterInstall.exe"
)
$installer = $installerCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $installer) {
    Exit-WithError "pdf24-PrinterInstall.exe не найден (искал в Program Files\PDF24). Сначала установи PDF24."
}

try {
    $sourcePrinter = Get-Printer -Name $SourcePrinterName
} catch {
    Exit-WithError "Принтер '$SourcePrinterName' не найден. Сначала установи PDF24."
}
$sourcePort = $sourcePrinter.PortName
# сюда копим порты уже обработанных клонов + источника -> ловим коллизию
# (клон сидит на чужом/общем порту) сразу по ходу цикла, а не постфактум.
$seenPorts = [System.Collections.Generic.HashSet[string]]::new()
[void]$seenPorts.Add($sourcePort)

if (-not (Test-Path $OutputDir)) {
    New-Item -ItemType Directory -Path $OutputDir | Out-Null
}

Write-Host ""
Write-Host "Установка $Count клонов принтера '$SourcePrinterName' ($BaseName-1 … $BaseName-$Count)."
Write-Host "Установщик: $installer"
Write-Host "Каталог autosave: $OutputDir"
Write-Host ""

# deletePrinter снимает принтер, но порт-объект в реестре спулера иногда
# остаётся висеть ("занят") — spooler не отпускает handle сам. Без рестарта
# спулера следующий addService на этот же порт падает/путается.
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

# addService НЕ пишет HKCU-ключ вообще (проверено: 100% повторяемо, вне
# зависимости от elevation, даже после >5с ожидания ключ не появляется —
# это не race condition, а нерабочий IPC в текущей сборке PDF24).
# Пишем ключ сами и здесь же чиним его для уже существующих принтеров —
# раньше existing-ветка полагалась только на наличие принтера и не видела,
# что ключ мог не записаться/потеряться после переустановки PDF24.
function Set-Pdf24AutoSaveRegistry {
    param([string]$Name, [string]$OutputDir)

    $expected = [ordered]@{
        Handler                = "autoSave"
        AutoSaveDir            = $OutputDir
        AutoSaveShowProgress   = 0
        AutoSaveOverwriteFile  = 1
        AutoSaveUseFileChooser = 0
        AutoSaveOpenDir        = 0
        # статичное имя на клон (не $fileName) -> файл всегда узнаваем по принтеру,
        # без коллизий между клонами при параллельном прогоне
        AutoSaveFilename       = $Name
    }

    $regPath = "HKCU:\Software\PDF24\Services\$Name"
    $before = if (Test-Path $regPath) { Get-ItemProperty -Path $regPath -ErrorAction SilentlyContinue } else { $null }
    $wasCorrect = $before -and -not ($expected.Keys | Where-Object { "$($before.$_)" -ne "$($expected[$_])" })

    if ($wasCorrect) {
        return $true
    }

    if (-not (Test-Path $regPath)) {
        New-Item -Path $regPath -Force | Out-Null
    }
    foreach ($key in $expected.Keys) {
        $type = if ($key -eq "Handler" -or $key -eq "AutoSaveDir" -or $key -eq "AutoSaveFilename") { "String" } else { "DWord" }
        Set-ItemProperty -Path $regPath -Name $key -Value $expected[$key] -Type $type
    }

    return $false
}

function Install-Pdf24Clone {
    param([string]$Name, [string]$OutputDir)

    # -serviceName делает имя Services-ключа предсказуемым (=$Name),
    # иначе пришлось бы угадывать, как PDF24 назвал сервис сам.
    & $installer installPrinter -printerName $Name -serviceName $Name addService
    if ($LASTEXITCODE -ne 0) {
        throw "pdf24-PrinterInstall.exe (addService) вернул код $LASTEXITCODE"
    }
    Set-Pdf24AutoSaveRegistry -Name $Name -OutputDir $OutputDir | Out-Null
}

$results = foreach ($i in 1..$Count) {
    $name = "$BaseName-$i"
    Write-Host "[$i/$Count] $name ... " -NoNewline
    $existing = Get-Printer -Name $name -ErrorAction SilentlyContinue
    if ($existing) {
        try {
            if ($existing.PortName -eq $sourcePort -or $seenPorts.Contains($existing.PortName)) {
                # порт общий с источником/другим клоном -> задания снова пишут
                # в один registry-профиль (см. шапку файла). Регистрозаписью
                # тут не отделаться — порт назначается только при создании,
                # поэтому пересоздаём: deletePrinter снимает порт+сервис,
                # addService выдаёт новый уникальный порт.
                $oldPort = $existing.PortName
                & $installer deletePrinter -printerName $name
                if ($LASTEXITCODE -ne 0) {
                    throw "pdf24-PrinterInstall.exe (deletePrinter) вернул код $LASTEXITCODE"
                }
                Remove-Pdf24OrphanPort -PortName $oldPort
                Install-Pdf24Clone -Name $name -OutputDir $OutputDir
                $newPort = (Get-Printer -Name $name).PortName
                # Add возвращает false, если порт уже был в сете -> пересоздание
                # не помогло (PDF24 снова выдал чужой/общий порт). Раньше
                # результат отбрасывался ([void]) и статус врал про успех.
                if ($seenPorts.Add($newPort)) {
                    $row = [PSCustomObject]@{ Name = $name; Status = "Уже существовал, порт общий -> пересоздан ($newPort)" }
                } else {
                    $row = [PSCustomObject]@{ Name = $name; Status = "Уже существовал, пересоздание НЕ помогло — новый порт снова общий ($newPort)" }
                }
            } else {
                [void]$seenPorts.Add($existing.PortName)
                $wasCorrect = Set-Pdf24AutoSaveRegistry -Name $name -OutputDir $OutputDir
                $status = if ($wasCorrect) { "Уже существует (реестр ок)" } else { "Уже существует (реестр починен)" }
                $row = [PSCustomObject]@{ Name = $name; Status = $status }
            }
        } catch {
            $row = [PSCustomObject]@{ Name = $name; Status = "Ошибка: уже существует, починить не удалось: $($_.Exception.Message)" }
        }
    } else {
        try {
            Install-Pdf24Clone -Name $name -OutputDir $OutputDir
            [void]$seenPorts.Add((Get-Printer -Name $name).PortName)
            $row = [PSCustomObject]@{ Name = $name; Status = "Создан (порт+сервис свои, autosave -> $OutputDir\$name.pdf)" }
        } catch {
            $row = [PSCustomObject]@{ Name = $name; Status = "Ошибка: $($_.Exception.Message)" }
        }
    }
    $color = if ($row.Status -match 'Ошибка|НЕ помогло') { 'Red' }
        elseif ($row.Status -match 'существует|пересоздан|починен') { 'Yellow' }
        else { 'Green' }
    Write-Host $row.Status -ForegroundColor $color
    $row
}

Write-Host ""
$results | Format-Table -AutoSize | Out-Host

# Резидент pdf24.exe кэширует список Services при старте — раз мы писали ключи
# напрямую (без addService IPC), он их не увидит, пока не перезапустится.
# Только СВОЯ сессия: на RDP/терминал-сервере у каждого юзера свой pdf24.exe
# в своей SessionId — "-ne 0" ловил их все и валил чужие резиденты чужим юзерам.
$currentSessionId = (Get-Process -Id $PID).SessionId
$pdf24Proc = Get-Process pdf24 -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $currentSessionId }
if ($pdf24Proc) {
    Write-Host "Перезапуск резидента pdf24.exe в текущей сессии (чтобы подхватил новые Services-ключи)..."
    $oldPid = $pdf24Proc[0].Id
    $pdf24Exe = $pdf24Proc[0].Path
    $pdf24Proc | Stop-Process -Force
    Wait-Process -Id $oldPid -Timeout 10 -ErrorAction SilentlyContinue

    if ($pdf24Exe) { Start-Process $pdf24Exe }
    # ждём реального старта нового процесса вместо слепого sleep — на медленной
    # машине 2с могло не хватить, и печать ушла бы в несуществующий резидент.
    $deadline = (Get-Date).AddSeconds(10)
    $newProc = $null
    while ((Get-Date) -lt $deadline) {
        $newProc = Get-Process pdf24 -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $currentSessionId -and $_.Id -ne $oldPid }
        if ($newProc) { break }
        Start-Sleep -Milliseconds 300
    }
    if ($newProc) {
        Write-Host "Резидент перезапущен (PID $($newProc[0].Id))."
    } else {
        Write-Warning "Резидент pdf24.exe не поднялся за 10с после рестарта — проверь вручную (Get-Process pdf24)."
    }
} else {
    Write-Host "Резидент pdf24.exe в текущей сессии не найден — пропускаю рестарт."
}

Write-Host ""
Write-Host "Проверка (должны быть разные порты у каждого клона):"
$expectedCloneNames = 1..$Count | ForEach-Object { "$BaseName-$_" }
$finalClones = @($expectedCloneNames | ForEach-Object { Get-Printer -Name $_ -ErrorAction SilentlyContinue })
$finalClones | Format-Table Name, DriverName, PortName -AutoSize | Out-Host

# та же диагностика коллизий портов, что в Test-Pdf24ParallelPrint.ps1 — чтобы
# проблема всплыла сразу тут, а не только при отдельном запуске теста.
$portCheckList = @([PSCustomObject]@{ Name = $sourcePrinter.Name; PortName = $sourcePrinter.PortName }) + $finalClones
$duplicatePorts = $portCheckList | Group-Object PortName | Where-Object { $_.Count -gt 1 }
if ($duplicatePorts) {
    foreach ($group in $duplicatePorts) {
        Write-Host "ПОРТ ОБЩИЙ: $($group.Name) -> $($group.Group.Name -join ', ')" -ForegroundColor Red
    }
    Write-Warning "addService не выдал уникальный порт для указанных выше принтеров — см. 'Известные грабли' в Guide.md, прогони скрипт заново."
} else {
    Write-Host "Порты клонов уникальны — коллизий нет." -ForegroundColor Green
}

Write-Host ""
Write-Host "Проверка связи очередь -> PDF24-сервис -> настройки пользователя:"
$bindingResults = @($expectedCloneNames | ForEach-Object {
    & $bindingValidator `
        -PrinterName $_ `
        -ServiceName $_ `
        -ExpectedDriverName $sourcePrinter.DriverName `
        -ExpectedOutputDir $OutputDir `
        -ExpectedAutoSaveFilename $_ `
        -PassThru
})
$invalidBindings = @($bindingResults | Where-Object { -not $_.Valid })
$failedClones = @($results | Where-Object { $_.Status -match 'Ошибка|НЕ помогло' })

Write-Host ""
if ($failedClones.Count -or $duplicatePorts -or $invalidBindings.Count) {
    Write-Host "НЕУДАЧА: ошибок клонов $($failedClones.Count), общих портов $(@($duplicatePorts).Count), неверных связей $($invalidBindings.Count)." -ForegroundColor Red
    exit 1
}

Write-Host "УСПЕХ: все $Count клонов установлены и связаны." -ForegroundColor Green
exit 0

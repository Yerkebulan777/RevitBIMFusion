<#
Test-Pdf24ParallelPrint.ps1
Проверка реальной параллельности печати на N клонах PDF24 (см. Install-Pdf24Printers.ps1).
Каждый принтер получает job в отдельном PowerShell-джобе (свой процесс/runspace),
задания стартуют одновременно.

Доказательство параллелизма — два независимых слоя:
1. Пересечение интервалов Start/End по времени (если бы печать шла последовательно,
   интервалы не пересекались бы).
2. N разных PDF-файлов в $OutputDir с ненулевым размером — подтверждает, что клоны
   пишут каждый в свой файл (а не один перезаписывает другого), и что каждое задание
   реально дошло до диска, а не просто "быстро завершилось" без содержимого.

Печатаемый документ теперь многостраничный (не 1 маленькая страница) — так задания
занимают заметное время и пересечение интервалов не является случайностью.
#>

param(
    [int]$PrinterCount = 5,
    [string]$BaseName = "PDF24",
    [int]$PageCount = 8,
    [string]$OutputRoot = "$env:USERPROFILE\PDF24-ParallelTest",
    [string]$OutputDir = "$env:USERPROFILE\PDF24-ParallelTest\Output"
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $OutputRoot)) {
    New-Item -ItemType Directory -Path $OutputRoot | Out-Null
}

# Берём РЕАЛЬНЫЕ имена клонов, а не диапазон 1..N — нумерация может быть с
# дырами (клон удалили вручную/скриптом), и 1..N тогда бьёт по несуществующим
# именам вместо реально установленных.
$pattern = "^$([regex]::Escape($BaseName))-\d+$"
$installedClones = Get-Printer -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match $pattern } |
    Sort-Object { [int]($_.Name -replace "^$([regex]::Escape($BaseName))-", '') }

if (-not $installedClones) {
    Write-Error "Клонов '$BaseName-N' не найдено. Сначала запусти Install-Pdf24Printers.ps1."
    exit 1
}

if ($PrinterCount -gt $installedClones.Count) {
    Write-Warning "Запрошено $PrinterCount принтеров, установлено только $($installedClones.Count). Ограничиваю PrinterCount до $($installedClones.Count)."
    $PrinterCount = $installedClones.Count
}
if ($PrinterCount -le 0) {
    Write-Error "PrinterCount <= 0, тестировать нечего."
    exit 1
}

$testClones = $installedClones | Select-Object -First $PrinterCount

$printJob = {
    param($PrinterName, $Index, $PageCount)
    Add-Type -AssemblyName System.Drawing

    $start = Get-Date
    $doc = New-Object System.Drawing.Printing.PrintDocument
    $doc.PrinterSettings.PrinterName = $PrinterName
    $doc.DocumentName = $PrinterName

    if (-not $doc.PrinterSettings.IsValid) {
        return [PSCustomObject]@{
            Printer = $PrinterName; Index = $Index
            Start = $start; End = $start; DurationMs = 0
            Ok = $false; Error = "Принтер не найден/невалиден"
        }
    }

    $page = 0
    $doc.add_PrintPage({
        param($s, $e)
        $script:page++
        $titleFont = New-Object System.Drawing.Font("Arial", 22, [System.Drawing.FontStyle]::Bold)
        $bodyFont = New-Object System.Drawing.Font("Consolas", 10)
        $e.Graphics.DrawString("Parallel test #$Index - $PrinterName - page $script:page/$PageCount", $titleFont, [System.Drawing.Brushes]::Black, 40, 40)

        # плотный текстовый блок на страницу -> файл не крошечный, время рендера заметное
        $y = 100
        for ($line = 0; $line -lt 55; $line++) {
            $text = "line {0:D3} | printer={1} | page={2} | ts={3} | filler=$(('X' * 60))" -f $line, $PrinterName, $script:page, (Get-Date -Format o)
            $e.Graphics.DrawString($text, $bodyFont, [System.Drawing.Brushes]::Black, 40, $y)
            $y += 14
        }

        $e.HasMorePages = ($script:page -lt $PageCount)
    })

    try {
        $doc.Print()
        $end = Get-Date
        [PSCustomObject]@{
            Printer = $PrinterName; Index = $Index
            Start = $start; End = $end; DurationMs = ($end - $start).TotalMilliseconds
            Ok = $true; Error = ""
        }
    } catch {
        [PSCustomObject]@{
            Printer = $PrinterName; Index = $Index
            Start = $start; End = (Get-Date); DurationMs = 0
            Ok = $false; Error = $_.Exception.Message
        }
    }
}

Write-Host "Запуск $PrinterCount параллельных заданий печати ($PageCount стр. каждое)..."

# foreach по $testClones напрямую (не диапазоном индексов) — PowerShell 1..0
# для пустого набора даёт "1, 0" вместо пустой последовательности, что раньше
# запускало джобы на мусорные имена при нуле установленных клонов.
$jobs = @()
$idx = 0
foreach ($clone in $testClones) {
    $idx++
    $jobs += Start-Job -Name $clone.Name -ScriptBlock $printJob -ArgumentList $clone.Name, $idx, $PageCount
}

Wait-Job -Job $jobs | Out-Null
$results = $jobs | Receive-Job
$jobs | Remove-Job

$results = $results | Sort-Object Start

$results | Format-Table Printer, Start, End, DurationMs, Ok, Error -AutoSize

# слой 1: пересечение интервалов Start/End -> подтверждение реального параллелизма
$overlaps = 0
for ($i = 1; $i -lt $results.Count; $i++) {
    if ($results[$i].Start -lt $results[$i-1].End) { $overlaps++ }
}

Write-Host ""
if ($overlaps -gt 0) {
    Write-Host "Параллелизм подтверждён (интервалы): найдено $overlaps пересечений Start/End." -ForegroundColor Green
} else {
    Write-Host "Пересечений интервалов не найдено — задания могли выполниться последовательно." -ForegroundColor Yellow
}

# слой 2: PDF24 autosave пишет на диск асинхронно после Print() -> подождать файлы
Write-Host ""
Write-Host "Проверка выходных файлов в $OutputDir (ждём до 20с)..."
$expectedFiles = $testClones | ForEach-Object { Join-Path $OutputDir "$($_.Name).pdf" }
$deadline = (Get-Date).AddSeconds(20)
do {
    $foundCount = ($expectedFiles | Where-Object { Test-Path $_ }).Count
    if ($foundCount -eq $expectedFiles.Count) { break }
    Start-Sleep -Milliseconds 500
} while ((Get-Date) -lt $deadline)

$fileReport = foreach ($f in $expectedFiles) {
    if (Test-Path $f) {
        $size = (Get-Item $f).Length
        [PSCustomObject]@{ File = $f; Exists = $true; SizeBytes = $size }
    } else {
        [PSCustomObject]@{ File = $f; Exists = $false; SizeBytes = 0 }
    }
}
$fileReport | Format-Table -AutoSize

$missing = ($fileReport | Where-Object { -not $_.Exists }).Count
$tiny = ($fileReport | Where-Object { $_.Exists -and $_.SizeBytes -lt 1024 }).Count
if ($missing -eq 0 -and $tiny -eq 0) {
    Write-Host "Файлы подтверждены: $($expectedFiles.Count) разных PDF, все ненулевого размера." -ForegroundColor Green
} elseif ($missing -gt 0) {
    Write-Host "$missing файлов не появилось — клоны, вероятно, не настроены (см. Install-Pdf24Printers.ps1 / Guide.md)." -ForegroundColor Red
} else {
    Write-Host "$tiny файлов подозрительно маленькие (<1KB) — проверь AutoSaveProfile клона." -ForegroundColor Yellow
}

$csvPath = Join-Path $OutputRoot "report_$(Get-Date -Format 'yyyyMMdd_HHmmss').csv"
$results | Export-Csv -Path $csvPath -NoTypeInformation -Encoding UTF8
Write-Host "Отчёт сохранён: $csvPath"

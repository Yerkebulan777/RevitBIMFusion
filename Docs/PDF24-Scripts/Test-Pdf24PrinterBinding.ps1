param(
    [string]$PrinterName = "PDF24",
    [string]$ServiceName = "PDF",
    [string]$ExpectedDriverName = "PDF24",
    [string]$ExpectedOutputDir,
    [string]$ExpectedAutoSaveFilename,
    [switch]$PassThru
)

$ErrorActionPreference = "Stop"
$problems = [System.Collections.Generic.List[string]]::new()

$printer = Get-Printer -Name $PrinterName -ErrorAction SilentlyContinue
if (-not $printer) {
    $problems.Add("Очередь '$PrinterName' не найдена.")
}

$printerPort = if ($printer) {
    Get-PrinterPort -Name $printer.PortName -ErrorAction SilentlyContinue
} else {
    $null
}
if ($printer -and -not $printerPort) {
    $problems.Add("Порт '$($printer.PortName)' не найден.")
}

$windowsPrinterPath = "HKLM:\SYSTEM\CurrentControlSet\Control\Print\Printers\$PrinterName"
$windowsPrinter = if (Test-Path -LiteralPath $windowsPrinterPath) {
    Get-ItemProperty -LiteralPath $windowsPrinterPath
} else {
    $problems.Add("Раздел очереди '$windowsPrinterPath' не найден.")
    $null
}

$machineServicePath = "HKLM:\SOFTWARE\PDF24\Services\$ServiceName"
$machineService = if (Test-Path -LiteralPath $machineServicePath) {
    Get-ItemProperty -LiteralPath $machineServicePath
} else {
    $problems.Add("Системный сервис '$machineServicePath' не найден.")
    $null
}

$userServicePath = "HKCU:\Software\PDF24\Services\$ServiceName"
$userService = if (Test-Path -LiteralPath $userServicePath) {
    Get-ItemProperty -LiteralPath $userServicePath
} else {
    $problems.Add("Пользовательские настройки '$userServicePath' не найдены.")
    $null
}

if ($printer) {
    if ($printer.DriverName -ne $ExpectedDriverName) {
        $problems.Add("Драйвер '$($printer.DriverName)' вместо '$ExpectedDriverName'.")
    }
    if (-not $printer.PortName.StartsWith("\\.\pipe\PDFPrint", [StringComparison]::OrdinalIgnoreCase)) {
        $problems.Add("Порт '$($printer.PortName)' не является портом PDF24.")
    }
}

if ($printer -and $windowsPrinter -and $windowsPrinter.Port -ne $printer.PortName) {
    $problems.Add("Порт раздела очереди '$($windowsPrinter.Port)' не совпадает с '$($printer.PortName)'.")
}
if ($printer -and $machineService -and $machineService.Port -ne $printer.PortName) {
    $problems.Add("Порт сервиса '$($machineService.Port)' не совпадает с '$($printer.PortName)'.")
}

if ($userService -and $PSBoundParameters.ContainsKey("ExpectedOutputDir")) {
    $expected = [ordered]@{
        Handler                = "autoSave"
        AutoSaveDir            = $ExpectedOutputDir
        AutoSaveShowProgress   = 0
        AutoSaveOverwriteFile  = 1
        AutoSaveUseFileChooser = 0
        AutoSaveOpenDir        = 0
        AutoSaveFilename       = $ExpectedAutoSaveFilename
    }
    foreach ($key in $expected.Keys) {
        if ("$($userService.$key)" -ne "$($expected[$key])") {
            $problems.Add("$key='$($userService.$key)' вместо '$($expected[$key])'.")
        }
    }
}

$result = [PSCustomObject]@{
    PrinterName          = $PrinterName
    DriverName           = $printer.DriverName
    QueuePort            = $printer.PortName
    WindowsRegistryPort  = $windowsPrinter.Port
    PortDescription      = $printerPort.Description
    PrinterHostAddress   = $printerPort.PrinterHostAddress
    ServiceName          = $ServiceName
    ServiceRegistryPort  = $machineService.Port
    UserSettingsPath     = $userServicePath
    Handler              = $userService.Handler
    AutoSaveDir          = $userService.AutoSaveDir
    AutoSaveFilename     = $userService.AutoSaveFilename
    Valid                = $problems.Count -eq 0
    Problems             = $problems -join " "
}

$result | Format-List | Out-Host

if (-not $result.Valid -and -not $PassThru) {
    throw "Связь принтера '$PrinterName' с PDF24-сервисом '$ServiceName' не подтверждена: $($result.Problems)"
}

$result

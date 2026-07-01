$ErrorActionPreference = "Stop"

$validator = Join-Path $PSScriptRoot "Test-Pdf24PrinterBinding.ps1"
if (-not (Test-Path -LiteralPath $validator)) {
    throw "FAIL: Test-Pdf24PrinterBinding.ps1 ещё не создан."
}

$validResult = & $validator -PassThru
if (-not $validResult.Valid) {
    throw "FAIL: стандартный PDF24 не прошёл проверку."
}

$invalidResult = & $validator -ServiceName "__missing_pdf24_service__" -PassThru
if ($invalidResult.Valid) {
    throw "FAIL: отсутствующий PDF24-сервис ошибочно признан корректным."
}

Write-Host "PASS: связь PDF24 с реестром определяется корректно." -ForegroundColor Green

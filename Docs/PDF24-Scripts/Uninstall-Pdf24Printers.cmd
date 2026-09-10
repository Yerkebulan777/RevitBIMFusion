@echo off
setlocal
cd /d "%~dp0"

net session >nul 2>&1
if errorlevel 1 (
    echo Requesting administrator rights...
    if "%*"=="" (
        powershell.exe -NoProfile -Command "Start-Process -LiteralPath '%~f0' -Verb RunAs"
    ) else (
        powershell.exe -NoProfile -Command "Start-Process -LiteralPath '%~f0' -ArgumentList '%*' -Verb RunAs"
    )
    exit /b
)

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Uninstall-Pdf24Printers.ps1" %*
set "EXITCODE=%ERRORLEVEL%"
pause
exit /b %EXITCODE%

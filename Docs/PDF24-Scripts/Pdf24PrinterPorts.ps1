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

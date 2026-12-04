# Управление виртуальными принтерами PDF24

Скрипты PowerShell для настройки параллельной печати PDF в несколько потоков через клонирование очередей принтера PDF24.

---

## Назначение скриптов

Установка и удаление используют общий файл `Pdf24PrinterPorts.ps1` из этой папки.

1. **`Install-Pdf24Printers.ps1`:** создаёт N клонов принтера `PDF24` (`PDF24-1`, `PDF24-2` и т.д.) с уникальными портами и разделами реестра `HKCU:\Software\PDF24\Services\<Имя>`. По умолчанию создаётся 9 клонов (+ 1 базовый = 10 принтеров). В конце проверяет связь очередей с сервисами.
2. **`Test-Pdf24ParallelPrint.ps1`:** тестовая параллельная печать на всех клонах одновременно с генерацией CSV-отчёта для подтверждения реальной параллельной работы.
3. **`Uninstall-Pdf24Printers.ps1`:** удаляет все клоны `PDF24-N` из системы (базовый принтер `PDF24` остаётся).
4. **`Test-Pdf24PrinterBinding.ps1`:** диагностика привязки конкретной очереди Windows к сервису автосохранения PDF24.
5. **`Test-Pdf24PrinterBinding.SelfTest.ps1`:** самопроверка диагностического скрипта на тестовых данных.
6. **`Dump-PrinterForms.ps1`:** формы бумаги принтера (размер, область печати, флаги); параметры `-PrinterName` (по умолчанию `PDF24`) и `-NamePattern` (regex по имени формы). Формы общие для всех очередей. Используйте вместо `Get-PrintConfiguration`: у того вывод огромный.

Worker `RevitBIMFusion` автоматически находит базовый `PDF24` и все клоны `PDF24-N`, распределяя задания печати между параллельными процессами через системные мьютексы. Экспорт PDF по кнопке использует только базовый `PDF24`.

---

## Использование

Обычный способ — двойной щелчок по `.cmd` или запуск `.cmd` из уже повышенного `cmd` / PowerShell:

- `Install-Pdf24Printers.cmd`
- `Uninstall-Pdf24Printers.cmd`

Обёртка сама запрашивает права администратора (UAC) и запускает скрипт через `powershell -NoProfile -ExecutionPolicy Bypass -File ...` (Bypass только для этого процесса). После завершения ждёт клавишу (`pause`), чтобы окно не закрылось.

Политика `Restricted` на чистой Windows — норма: прямой `.\Install-Pdf24Printers.ps1` даже не стартует (`PSSecurityException`). Системную ExecutionPolicy менять не нужно.

Если запускаете `.ps1` напрямую (уже от администратора):

```powershell
cd путь\к\RevitBIMFusion\Docs\PDF24-Scripts
powershell -NoProfile -ExecutionPolicy Bypass -File .\Install-Pdf24Printers.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\Install-Pdf24Printers.ps1 -Count 5
powershell -NoProfile -ExecutionPolicy Bypass -File .\Uninstall-Pdf24Printers.ps1
```

Скрипты пишут в консоль ход работы и итоговый баннер **УСПЕХ** / **НЕУДАЧА** (зелёный / красный). Код выхода: `0` или `1`.

Проверка установленных очередей:

```powershell
Get-Printer | Where-Object { $_.Name -like "PDF24-*" } | Format-Table Name, PortName
```

### Проверка параллельной печати

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Test-Pdf24ParallelPrint.ps1
```

Скрипт проверяет одновременность интервалов печати и наличие созданных ненулевых PDF-файлов для каждого принтера.

### Диагностика связи принтера

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Test-Pdf24PrinterBinding.ps1 -PrinterName "PDF24-1" -ServiceName "PDF24-1"
```

---

## Особенности и устранение неполадок

- **Кэш очереди печати:** если после создания клоны не отображаются в системе, перезапустите диспетчер очереди печати: `Restart-Service -Name Spooler -Force`.
- **Резидентный процесс:** фоновый процесс `pdf24.exe` должен быть запущен в сессии пользователя для обработки очереди автосохранения.

# PDF24-Scripts — Guide

Клонирование PDF24-принтера для параллельной печати. 3 скрипта, порядок важен.

## Файлы

1. **Install-Pdf24Printers.ps1** — создаёт N клонов принтера "PDF24" через `pdf24-PrinterInstall.exe` (родной установщик PDF24). Каждый клон получает СВОЙ порт и свой registry-сервис `HKCU:\Software\PDF24\Services\<Имя>` с отдельным `AutoSaveDir`/`AutoSaveFilename` — задания клонов не перезаписывают файл друг друга. По умолчанию N=9 клонов + сам "PDF24" = 10 принтеров всего.
2. **Test-Pdf24ParallelPrint.ps1** — печатает параллельно на N клонах многостраничные документы (не крошечные), проверяет: (1) пересечение интервалов Start/End (доказательство реального параллелизма), (2) появление N разных PDF-файлов ненулевого размера на диске. CSV-отчёт.
3. **Uninstall-Pdf24Printers.ps1** — откат: удаляет клоны (принтер + порт + registry-сервис через `pdf24-PrinterInstall.exe deletePrinter`), "PDF24" не трогает.

## Требования

- PDF24 уже установлен, принтер "PDF24" виден в системе.
- `pdf24-PrinterInstall.exe` присутствует в `%ProgramFiles%\PDF24\` или `%ProgramFiles(x86)%\PDF24\` (ставится вместе с PDF24 Creator).
- PowerShell от администратора (создание/удаление принтера и порта требует elevation).

## Запуск

Открой PowerShell от администратора (Ctrl+Shift+Enter или правой кнопкой → "Запуск от имени администратора"), перейди в папку:

```powershell
cd "$env:USERPROFILE\Documents\PDF24-Scripts"
```

### 1. Установка клонов

```powershell
.\Install-Pdf24Printers.ps1                  # 9 клонов (по умолчанию) + PDF24 = 10 принтеров всего
.\Install-Pdf24Printers.ps1 -Count 5         # 5 клонов
.\Install-Pdf24Printers.ps1 -BaseName "MyPDF"
```

Проверка результата — у каждого клона должен быть СВОЙ `PortName` (не `\\.\pipe\PDFPrint` у всех подряд):

Настройки PDF24 находятся в `HKEY_CURRENT_USER\Software\PDF24\Services` (`HKCU:\Software\PDF24\Services` в PowerShell), не в `HKEY_LOCAL_MACHINE`. Профиль стандартного принтера — `...\Services\PDF`, профили клонов — `...\Services\<Имя принтера>`.

```powershell
Get-Printer | Where-Object { $_.Name -like "PDF24-*" } | Format-Table Name, DriverName, PortName
Get-ChildItem HKCU:\Software\PDF24\Services   # должен появиться ключ на каждый клон
Get-ItemProperty HKCU:\Software\PDF24\Services\PDF   # настройки стандартного принтера
```

### 2. Тест параллельной печати

```powershell
.\Test-Pdf24ParallelPrint.ps1                 # 5 принтеров (по умолчанию)
.\Test-Pdf24ParallelPrint.ps1 -PrinterCount 10
```

Смотри вывод — два независимых подтверждения:

- "Параллелизм подтверждён (интервалы)" = пересечения Start/End найдены (не последовательное выполнение).
- "Файлы подтверждены: N разных PDF..." = каждый клон реально записал СВОЙ файл в `$env:USERPROFILE\PDF24-ParallelTest\Output` (`PDF24-1.pdf`, `PDF24-2.pdf`, ...), ненулевого размера.

Оба слоя нужны вместе: интервалы доказывают параллелизм печати, файлы — что это не совпадение и не перезапись одного файла разными заданиями (старая проблема с shared-профилем "PDF" — см. ниже — так и проявлялась бы: интервалы пересекались, но выжил бы только последний файл).

Отчёт CSV — в `$env:USERPROFILE\PDF24-ParallelTest`.

### 3. Откат (удаление клонов)

```powershell
.\Uninstall-Pdf24Printers.ps1                 # удалит PDF24-1..9
.\Uninstall-Pdf24Printers.ps1 -Count 5        # если ставил -Count 5
```

Скрипт идемпотентен — не найденные принтеры просто пропускает.

## Известные грабли

- **⚠️ Не проверено на живом PDF24** — эти скрипты писались/правились на машине без установленного PDF24, поэтому синтаксис `pdf24-PrinterInstall.exe installPrinter -serviceName ... addService` и точное имя создаваемого registry-ключа задокументированы по внешним источникам, не протестированы напрямую. Первый прогон делай с `-Count 2` и проверяй `Get-ChildItem HKCU:\Software\PDF24\Services` и `Get-Printer ... PortName` перед тем как ставить все 9.
- **"Не появился registry-ключ / PortName у клонов одинаковый"** — значит `addService` отработал не так, как ожидалось (другая версия PDF24 / другой синтаксис CLI). Проверь актуальный синтаксис: `pdf24-PrinterInstall.exe` без параметров печатает список команд.
- **Файлы не появляются в `Output`, хотя печать прошла** — PDF24 конвертирует и сохраняет асинхронно после возврата `Print()`. `Test-Pdf24ParallelPrint.ps1` ждёт до 20с; если PDF24 дольше — увеличь ожидание в скрипте.
- **Мойбоке (кракозябры) в ошибках** — если видишь `Р—Р°РїСѓСЃС‚Рё...` вместо русского текста, значит скрипт не в UTF-8 BOM. Пересохрани через любой редактор как "UTF-8 with BOM" или PowerShell:
  ```powershell
  $c = Get-Content .\ИмяСкрипта.ps1 -Raw
  [System.IO.File]::WriteAllText("C:\путь\ИмяСкрипта.ps1", $c, [System.Text.Encoding]::UTF8)
  ```
- **"Только один принтер виден"** — обычно кэш "Устройства и принтеры" не обновился. Проверяй через `Get-Printer` в PowerShell, не через Панель управления. Если правда не создались — перезапусти службу печати: `Restart-Service -Name Spooler -Force` (из-под администратора).
- **CommandNotFoundException** — запускаешь не из папки скриптов. Сначала `cd "$env:USERPROFILE\Documents\PDF24-Scripts"`.

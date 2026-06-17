# BIM Plugin Contract

Спецификация JSON-контракта для **Revit AddIn** (RevitBIMFusion).

## Обзор

AddIn читает `TaskFile`, выполняет команду, атомарно пишет `ResultFile` в путь `task.resultFilePath`.

> **Критично:** AddIn обязан использовать `resultFilePath` из task-файла, а не выводить собственный путь.

---

## TaskFile

**Имя файла:** `task_{commandId}_{attemptToken}.json`

```json
{
  "contractVersion": "0.1",
  "commandId": 42,
  "commandText": "PDF",
  "filePath": "C:/Projects/building.rvt",
  "resultFilePath": "C:/Tasks/result_42_abc123.json",
  "options": {}
}
```

| Поле | Тип | Обязательное | Описание |
|------|-----|:---:|---------|
| `contractVersion` | `string?` | ❌ | Версия контракта. Если указана — должна иметь поддержанный major version `0.x`. Отсутствие поля допустимо (backward compat со старыми task-файлами). Неизвестная major version → `ResultFile.Failed("Unsupported contract version: ...")`. |
| `commandId` | `int` | ✅ | Уникальный ID команды |
| `commandText` | `string` | ✅ | Тип команды: `PDF`, `DWG`, `NWC` (см. таблицу ниже) |
| `filePath` | `string` | ✅ | Абсолютный путь к `.rvt` файлу. AddIn валидирует: расширение `.rvt` + файл существует. |
| `resultFilePath` | `string` | ✅ | Абсолютный путь куда AddIn **обязан** записать ResultFile |
| `options` | `JsonElement?` | ❌ | Расширяемый JSON с доп. параметрами. Типизирован как `System.Text.Json.JsonElement?` чтобы не терять форму сложных JSON-объектов при десериализации. Поддержанные ключи перечислены ниже; неизвестные ключи игнорируются. |

### Поддержанные `options`

`BimTaskExecutor` читает только небольшой whitelist ключей. Все имена сравниваются case-insensitive.

| Ключ | Тип | Default | Команды | Описание |
|------|-----|---------|---------|----------|
| `continueOnError` | `bool` | `false` | PDF, DWG | Если `true`, экспорт продолжает обработку листов после ошибки. Внутри AddIn это инвертируется в `StopOnFirstError = false`. |
| `openFolder` | `bool` | `false` для WorkerBridge | PDF, DWG, NWC | Если `true`, после успешного экспорта открывает папку в Explorer. Для headless/TelegramBot обычно оставлять `false`. |
| `addBookmarks` | `bool` | текущая настройка `PrinterPdfConfig` | PDF | Сейчас логируется как принятая опция; прямое подключение к `PrinterPdfConfig` — follow-up. |
| `paperFormat` | `string` | текущая настройка `PrinterPdfConfig` | PDF | Сейчас логируется как принятая опция; прямое подключение — follow-up. |
| `orientation` | `string` | текущая настройка `PrinterPdfConfig` | PDF | Сейчас логируется как принятая опция; прямое подключение — follow-up. |
| `dpi` | `number` | текущая настройка `PrinterPdfConfig` | PDF | Сейчас логируется как принятая опция; прямое подключение — follow-up. |

Неизвестные ключи сохраняются в `ExportRequest.TaskOptions`, но процессоры могут их игнорировать.

---

## ResultFile

AddIn записывает в путь `task.resultFilePath`.

```json
{
  "contractVersion": "0.1",
  "status": "done",
  "outputFiles": ["C:/Export/Sheet-A1.pdf"]
}
```

```json
{
  "contractVersion": "0.1",
  "status": "failed",
  "errorMessage": "Document is not saved",
  "outputFiles": []
}
```

```json
{
  "contractVersion": "0.1",
  "status": "failed",
  "errorMessage": "AddIn failed: Object reference not set to an instance of an object.",
  "errorDetails": "System.NullReferenceException: ...\n   at WorkerBridge.Commands.WorkerCommandHandler.Execute ...",
  "outputFiles": []
}
```

| Поле | Тип | Описание |
|------|-----|----------|
| `contractVersion` | `string` | Всегда `"0.1"`. |
| `status` | `ResultStatus` (enum) | `"done"`, `"failed"` или `"cancelled"`. Сериализуется в JSON как camelCase-строка через `JsonStringEnumConverter`. |
| `errorMessage` | `string?` | Краткое сообщение об ошибке. `null` при `done` |
| `errorDetails` | `string?` | Полный stack trace / диагностика. `null` при `done` и при "ожидаемых" сбоях. Заполняется при неожиданных исключениях. |
| `outputFiles` | `string[]` | Пути к созданным файлам. Может быть пустым |

---

## CLI-аргументы

Revit.exe запускается с тремя аргументами:

```
/path/to/Revit.exe /command "{CommandText}" "{FilePath}" "{TaskFilePath}"
```

| Позиция | Аргумент | Пример | Обязательный |
|:-------:|---------|--------|:------------:|
| 0 | Исполняемый файл Revit | `Revit.exe` или полный путь | ✅ |
| 1 | `/command` | Ключ команды Revit API | ✅ |
| 2 | `commandText` | `"PDF"` | ✅ |
| 3 | `filePath` | `"C:\\Projects\\building.rvt"` | ✅ |
| 4 | `taskFilePath` | `"C:\\Temp\\task_42_abc123.json"` | ✅ |

> **Важно:** аргументы передаются Revit.exe в **кавычках** (`"..."`), чтобы корректно обрабатывать пути с пробелами.

### Алгоритм ResolveTaskFilePath

`WorkerCommandHandler.ResolveTaskFilePath` работает следующим образом:

1. Сканирует `Environment.GetCommandLineArgs()` — берёт **первый существующий** аргумент, оканчивающийся на `.json`.
2. Позиция JSON-аргумента не важна — это делает `ResolveTaskFilePath` нечувствительным к порядку аргументов.
3. Проверяет `File.Exists()` — найденный путь должен указывать на существующий файл.
4. **Fallback для ручной отладки:** если ни один аргумент не является существующим `.json` — показывает `OpenFileDialog` для выбора task-файла вручную.

### Кросс-совместимость

- **Обратные слэши** (`\`) и **прямые слэши** (`/`) в путях корректно обрабатываются — `File.Exists`, `Path.GetDirectoryName` и `Path.Combine` на Windows работают с обоими разделителями.
- **Пробелы в путях:** должны быть заключены в кавычки при передаче через CLI. JSON-сериализация (`System.Text.Json`) корректно экранирует пути с пробелами.
- **UNC-пути** (`\\server\share\file.rvt`) поддерживаются через стандартные .NET I/O API.
- **Git Bash / WSL стиль** (`/c/Projects/file.rvt`) **НЕ поддерживается** — Windows-native пути обязательны.

---

## Как AddIn читает TaskFile

1. Revit запускается с CLI-аргументами (см. § CLI-аргументы).
2. `WorkerCommandHandler.ResolveTaskFilePath` находит JSON-аргумент.
3. `TaskFileParser.Parse` десериализует JSON, валидирует обязательные поля `commandText`, `filePath`, `resultFilePath`. `BimTaskExecutor.Execute` дополнительно валидирует: `contractVersion` (поддерживается major version `0.x`), `filePath` (расширение `.rvt` + файл существует).
4. При отсутствии обязательных полей кидает `InvalidDataException` (ResultFile не пишется).

---

## Как AddIn пишет ResultFile

Атомарная запись через `.tmp` → rename. Реализация в `ResultFileWriter.Write`:

1. Создаёт директорию `resultFilePath`, если её нет.
2. Сериализует `ResultFile` в `{resultFilePath}.tmp`.
3. Переименовывает `.tmp` в `resultFilePath`:
   - На .NET 5+ (`REVIT2025`/`REVIT2026`): `File.Move(tmp, resultFilePath, overwrite: true)`
   - На .NET Framework 4.x (`REVIT2019`/`REVIT2023`/`REVIT2024`): `File.Delete(resultFilePath) + File.Move(tmp, resultFilePath)`

Это гарантирует атомарность записи.

---

**ResultFile пишется ВСЕГДА** при любом исходе выполнения команды (успех, ошибка, неизвестная команда, битый JSON, неожиданный crash в исполнителе). Реализация — `try/finally` в `WorkerCommandHandler.Execute` + `ResultFileWriter.WriteSafe`.

### Исключения (когда ResultFile НЕ пишется)

1. **Отмена выбора task-файла** (`OpenFileDialog` → `Cancel`). AddIn возвращает `Result.Cancelled` без записи ResultFile. Это **только** для manual debug; в production task-файл всегда передаётся.
2. **`task.ResultFilePath` пуст или null** — AddIn пытается записать fallback в `result_error.json` в текущей директории. Если не удалось — запись игнорируется.
3. **Запись в основной путь упала** (нет прав, диск заполнен, файл залочен) — AddIn пишет `resultFilePath + ".error.json"` рядом.
4. **AddIn не может запуститься** (ошибка CLI, Revit crash до вызова хендлера) — вне нашего контроля.

---

## Пути и Cross-Platform

### Формат путей

Все пути в контракте — **абсолютные Windows-пути** с буквой диска:

```
C:\Projects\building.rvt           # Windows-стиль (обратные слэши)
C:/Projects/building.rvt            # Альтернативный стиль (прямые слэши) — также поддерживается
```

### Нормализация

AddIn **не нормализует** разделители путей. Все .NET I/O API (`File.Exists`, `Path.Combine`, `Path.GetDirectoryName`) на Windows корректно обрабатывают оба стиля.

### Что НЕ поддерживается

| Стиль | Пример | Причина |
|-------|--------|--------|
| Git Bash | `/c/Projects/file.rvt` | Не является Windows-путем |
| WSL | `/mnt/c/Projects/file.rvt` | Linux-путь для Windows |
| Относительные пути | `../Projects/file.rvt` | Рабочая директория неизвестна |
| root-относительные | `\Projects\file.rvt` | Нет буквы диска |

---

## Поддерживаемые команды (`commandText`)

| Значение | Описание | Статус |
|---------|---------|:------:|
| `PDF` | Экспорт листов в PDF | ✅ |
| `DWG` | Экспорт в AutoCAD DWG | ✅ |
| `NWC` | Экспорт в Navisworks NWC | ✅ |
| `IFC` | Экспорт в IFC | 🔜 план → `NotImplemented: IFC. See BimPluginContract v0.x §Commands for supported list.` |
| `BIMDOC` | BIM-документация | 🔜 план → то же |
| `CLASHREP` | Clash report | 🔜 план → то же |
| `AUTORES` | Автоматическое разрешение коллизий | 🔜 план → то же |

> **Unknown command → `NotImplemented`-ошибка.** Префикс `NotImplemented:` позволяет различать "опечатка" / "фича в плане".

---

## JSON Schema

Официальные JSON Schema для валидации контракта на обеих сторонах:

| Документ | Файл |
|---------|------|
| TaskFile schema | [`TaskFile.schema.json`](TaskFile.schema.json) |
| ResultFile schema | [`ResultFile.schema.json`](ResultFile.schema.json) |

Схемы соответствуют реализации в `WorkerBridge/Core/Contracts.cs`. Рекомендуется использовать их для валидации на обеих сторонах.

---

## Реализация в RevitBIMFusion

| Контракт | Класс / файл |
|---------|-------------|
| Чтение TaskFile | `TaskFileParser` — `WorkerBridge/Core/JsonIo.cs` |
| Запись ResultFile | `ResultFileWriter` — `WorkerBridge/Core/JsonIo.cs` |
| TaskFile DTO | `TaskFile` — `WorkerBridge/Core/Contracts.cs` |
| ResultFile DTO | `ResultFile` — `WorkerBridge/Core/Contracts.cs` |
| JSON schemas | [`TaskFile.schema.json`](TaskFile.schema.json), [`ResultFile.schema.json`](ResultFile.schema.json) |
| Интерфейс исполнителя | `IBimTaskExecutor` — `WorkerBridge/Core/IBimTaskExecutor.cs` |
| Production-исполнитель | `BimTaskExecutor` — `RevitBIMFusion/Infrastructure/Worker/BimTaskExecutor.cs` (делегирует в `ExportCoordinator`) |
| Хендлер команды | `WorkerCommandHandler` — `WorkerBridge/Commands/WorkerCommandHandler.cs` |
| Диспетчер | `WorkerCommand` — `RevitBIMFusion/Commands/Dispatched/` |


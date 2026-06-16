# BIM Plugin Contract

Спецификация обмена между **Worker-оркестратором** и **Revit AddIn** (RevitBIMFusion).

## Обзор

Worker кладёт `TaskFile` в согласованную папку. AddIn читает файл, выполняет команду, атомарно пишет `ResultFile` в путь, указанный Worker-ом в `task.resultFilePath`.

> **Критично:** Worker — источник истины для `resultFilePath`. AddIn обязан использовать именно его, а не выводить собственный путь. Иначе Worker не найдёт результат.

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
| `contractVersion` | `string?` | ❌ | Версия контракта. Если указана — должна быть `"0.1"`. Отсутствие поля допустимо (backward compat со старыми task-файлами). Неизвестная версия → `ResultFile.Failed("Unsupported contract version: ...")`. |
| `commandId` | `int` | ✅ | Уникальный ID команды на стороне Worker |
| `commandText` | `string` | ✅ | Тип команды: `PDF`, `DWG`, `NWC` (см. таблицу ниже) |
| `filePath` | `string` | ✅ | Абсолютный путь к `.rvt` файлу. AddIn валидирует: расширение `.rvt` + файл существует. |
| `resultFilePath` | `string` | ✅ | Абсолютный путь куда AddIn **обязан** записать ResultFile |
| `options` | `JsonElement?` | ❌ | Расширяемый JSON с доп. параметрами. Исполнитель не читает (Worker пишет `{}`). Типизирован как `System.Text.Json.JsonElement?` чтобы не терять форму сложных JSON-объектов при десериализации. |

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

## CLI-аргументы (M5.3)

Worker запускает Revit.exe с тремя аргументами:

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

1. Revit запускается Worker-оркестратором с CLI-аргументами (см. § CLI-аргументы).
2. `WorkerCommandHandler.ResolveTaskFilePath` находит JSON-аргумент.
3. `TaskFileParser.Parse` десериализует JSON, валидирует обязательные поля `commandText`, `filePath`, `resultFilePath`. `BimTaskExecutor.Execute` дополнительно валидирует: `contractVersion` (если указан — должен быть `"0.1"`), `filePath` (расширение `.rvt` + файл существует).
4. При отсутствии обязательных полей кидает `InvalidDataException` (ResultFile не пишется).

---

## Как AddIn пишет ResultFile

Атомарная запись через `.tmp` → rename. Реализация в `ResultFileWriter.Write`:

1. Создаёт директорию `resultFilePath`, если её нет.
2. Сериализует `ResultFile` в `{resultFilePath}.tmp`.
3. Переименовывает `.tmp` в `resultFilePath`:
   - На .NET 5+ (`REVIT2025`/`REVIT2026`): `File.Move(tmp, resultFilePath, overwrite: true)`
   - На .NET Framework 4.x (`REVIT2019`/`REVIT2023`/`REVIT2024`): `File.Delete(resultFilePath) + File.Move(tmp, resultFilePath)`

Это гарантирует, что Worker не прочитает частично записанный файл.

---

**ResultFile пишется ВСЕГДА** при любом исходе выполнения команды (успех, ошибка, неизвестная команда, битый JSON, неожиданный crash в исполнителе). Реализация — `try/finally` в `WorkerCommandHandler.Execute` + `ResultFileWriter.WriteSafe`.

### Исключения (когда ResultFile НЕ пишется)

1. **Отмена выбора task-файла** (`OpenFileDialog` → `Cancel`). AddIn возвращает `Result.Cancelled` без записи ResultFile. Это **только** для manual debug; в production Worker всегда передаёт task-файл.
2. **`task.ResultFilePath` пуст или null** — AddIn пытается записать fallback в `result_error.json` в текущей директории. Если не удалось — запись игнорируется.
3. **Запись в основной путь упала** (нет прав, диск заполнен, файл залочен) — AddIn пишет `resultFilePath + ".error.json"` рядом.
4. **AddIn не может запуститься** (ошибка CLI, Revit crash до вызова хендлера) — вне нашего контроля.

### Статус "cancelled" (M5.3)

Поле `ResultStatus.Cancelled` (JSON: `"cancelled"`) **зарезервировано** для будущих сценариев:
- **Graceful shutdown Revit:** если Worker отправляет сигнал shutdown, AddIn может прервать команду
- **Отмена пользователем через UI:** пользователь нажал Cancel в Revit-диалоге во время экспорта
- **Таймаут Worker-а:** Worker убивает процесс Revit (Process.Kill), AddIn не успевает написать `"cancelled"`

На текущий момент (`v0.x`) AddIn **не пишет** `ResultFile.Status = "cancelled"` ни в одном сценарии.
Worker должен быть готов к появлению этого статуса в будущем и трактовать его как "попытка не засчитывается, retry".

---

## Таймауты и Retry Policy (M5.3)

Таймаут и retry реализованы **на стороне Worker-оркестратора** (TelegramBot). AddIn этих механизмов не имеет.

### Параметры TelegramBot

| Параметр | Значение по умолчанию | Описание |
|----------|----------------------|----------|
| `ProcessTimeoutMinutes` | `180` (3 часа) | Максимальное время выполнения одной команды. По истечении — `Process.Kill(true)`. |
| `MaxRetries` | `5` | Максимальное количество retry-попыток. |
| `RetryDelayBaseSeconds` | `60` (1 мин) | Базовая задержка перед первой retry. Растёт экспоненциально: base × 2^(attempt-1). |

### Экспоненциальная задержка retry

| Попытка | Задержка | Кумулятивно |
|:-------:|:--------:|:-----------:|
| 1 | 60s (1 мин) | 1 мин |
| 2 | 120s (2 мин) | 3 мин |
| 3 | 240s (4 мин) | 7 мин |
| 4 | 480s (8 мин) | 15 мин |
| 5 | 960s (16 мин) | 31 мин |

### Классификация ошибок

Worker различает два типа ошибок:

- **Permanent failures** (не retry): невалидный файл, неизвестная команда, неподдерживаемая версия Revit. Команда помечается `Failed` сразу.
- **Transient failures** (с retry): crash процесса, таймаут, недоступность диска/сети. Worker планирует retry с экспоненциальной задержкой.

### Рекомендации для AddIn

- Команда может выполняться до 3 часов. AddIn **не должен** иметь собственных жёстких таймаутов, меньших чем `ProcessTimeoutMinutes`.
- AddIn может получить `Process.Kill` от Worker при превышении таймаута. В этом случае ResultFile не пишется, Worker видит таймаут.

---

## Пути и Cross-Platform (M5.3)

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

### Path traversal validation

Worker (TelegramBot) валидирует пути через:
1. `Path.GetFullPath()` — нормализует `..`/`.` в абсолютный путь
2. Проверка `_fileSystemRoot` — путь должен быть внутри настроенной корневой директории
3. Проверка расширения файла (`.rvt`, `.rfa` и т.д.)
4. Проверка `FileAttributes.ReparsePoint` — символические ссылки запрещены

AddIn (`BimTaskExecutor`) валидирует только: расширение `.rvt` + файл существует. Path traversal — ответственность Worker.

---

## Как Worker трактует результат

| Ситуация | Поведение Worker |
|---------|-----------------|
| `result.status = "done"` | Команда выполнена успешно |
| `result.status = "failed"`, `resultFile` по основному пути | Команда провалилась, Worker классифицирует ошибку (permanent → fail, transient → retry) |
| `result.status = "failed"`, есть `resultFile.errorDetails` | Дополнительная диагностика для пользователя / dev-лога |
| `result.status = "cancelled"` (зарезервировано) | Попытка не засчитывается, Worker retry (см. § Cancelled) |
| `resultFile` по основному пути отсутствует, есть `.error.json` рядом | Worker читает fallback-файл, поведение как для `failed` |
| ResultFile отсутствует по таймауту (и нет fallback) | Worker считает попытку провалившейся, retry |
| Пользователь нажал Cancel в OpenFileDialog | **Только** при ручной отладке; в production-CLI Worker всегда передаёт task-файл |
| AddIn не может запуститься (ошибка CLI, нет файла) | Revit возвращает exit code ≠ 0; ResultFile не пишется |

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

> **Unknown command → `NotImplemented`-ошибка** (начиная с M5.1, см. M5.2). Worker может отличить "опечатка" / "фича в плане" по префиксу `NotImplemented:`.

---

## JSON Schema (M5.2)

Официальные JSON Schema для валидации контракта на обеих сторонах:

| Документ | Файл |
|---------|------|
| TaskFile schema | [`Docs/TaskFile.schema.json`](TaskFile.schema.json) |
| ResultFile schema | [`Docs/ResultFile.schema.json`](ResultFile.schema.json) |

Схемы соответствуют реализации в `WorkerBridge/Core/Contracts.cs`. Рекомендуется
использовать их для валидации на стороне Worker-оркестратора (TelegramBot).

---

## Реализация в RevitBIMFusion

| Контракт | Класс / файл |
|---------|-------------|
| Чтение TaskFile | `TaskFileParser` — `WorkerBridge/Core/JsonIo.cs` |
| Запись ResultFile | `ResultFileWriter` — `WorkerBridge/Core/JsonIo.cs` |
| TaskFile DTO | `TaskFile` — `WorkerBridge/Core/Contracts.cs` |
| ResultFile DTO | `ResultFile` — `WorkerBridge/Core/Contracts.cs` |
| JSON schemas | [`Docs/TaskFile.schema.json`](TaskFile.schema.json), [`Docs/ResultFile.schema.json`](ResultFile.schema.json) |
| Интерфейс исполнителя | `IBimTaskExecutor` — `WorkerBridge/Core/IBimTaskExecutor.cs` |
| Production-исполнитель | `BimTaskExecutor` — `RevitBIMFusion/Infrastructure/Worker/BimTaskExecutor.cs` (делегирует в `ExportCoordinator`) |
| Хендлер команды | `WorkerCommandHandler` — `WorkerBridge/Commands/WorkerCommandHandler.cs` |
| Диспетчер | `WorkerCommand` — `RevitBIMFusion/Commands/Dispatched/` |

---

## Аудит синхронизации с TelegramBot (M5.3, 2026-06-16)

> **Дата:** 2026-06-16
> **RevitBIMFusion:** `WorkerBridge/Core/Contracts.cs`, `WorkerBridge/Commands/WorkerCommandHandler.cs`
> **TelegramBot:** `TelegramBot.Core/Models/TaskFile.cs`, `TelegramBot.Core/Models/ResultFile.cs`,
  `TelegramBot.Core/Config/WorkerOptions.cs`, `TelegramBot.Worker/Services/ProcessRunner.cs`,
  `TelegramBot.Worker/Services/CommandPreparer.cs`

### TaskFile DTO

| Поле | RevitBIMFusion | TelegramBot | Статус |
|------|---------------|-------------|--------|
| `contractVersion` | `string?` с `[JsonPropertyName("contractVersion")]` | ❌ **Отсутствует** (`CreateTaskFile` не заполняет) | ❌ **CRITICAL** |
| `commandId` | `int` с `[JsonPropertyName("commandId")]` | `int` `CommandId` (camelCase default) | ✅ |
| `commandText` | `string` с `[JsonPropertyName("commandText")]` | `string` `CommandText` | ✅ |
| `filePath` | `string` с `[JsonPropertyName("filePath")]` | `string` `FilePath` (required) | ✅ |
| `resultFilePath` | `string` с `[JsonPropertyName("resultFilePath")]` | `string` `ResultFilePath` (required) | ✅ |
| `options` | `JsonElement?` с `[JsonPropertyName("options")]` | `Dictionary<string, string>?` `Options` | ⚠️ Тип разный, JSON совместим |

### ResultFile DTO

| Поле | RevitBIMFusion | TelegramBot | Статус |
|------|---------------|-------------|--------|
| `contractVersion` | `string` = "0.1" с `[JsonPropertyName("contractVersion")]` | ❌ **Отсутствует** | ❌ **CRITICAL** |
| `status` | `ResultStatus` enum (`Done`/`Failed`/`Cancelled`) с `JsonStringEnumConverter(camelCase)` | `string` `Status`, проверяет `"done"`/`"failed"` (case-insensitive) | ⚠️ `cancelled` не распознаётся → `ResultFileReadStatus.Invalid` |
| `errorMessage` | `string?` с `[JsonPropertyName("errorMessage")]` | `string?` `ErrorMessage` | ✅ |
| `errorDetails` | `string?` с `[JsonPropertyName("errorDetails")]` | ❌ **Отсутствует** | ❌ |
| `outputFiles` | `IReadOnlyList<string>` с `[JsonPropertyName("outputFiles")]` | `List<string>` `OutputFiles` | ✅ |

### Архитектурные расхождения (M5.3)

| Аспект | RevitBIMFusion | TelegramBot | Статус |
|--------|---------------|-------------|--------|
| **CLI-аргументы** | `ResolveTaskFilePath` сканирует все args на `.json` (позиция не важна) | `ArgumentsTemplate = "/command \"{CommandText}\" \"{FilePath}\" \"{TaskFilePath}\""` — 3 позиционных аргумента | ✅ **Совместимо:** первый `.json` в args — это `{TaskFilePath}` на 3-й позиции |
| **resultFilePath** | Пишет в `task.ResultFilePath` (абсолютный путь из JSON) | Читает из фиксированного пути `%TEMP%\result_{id}_{token}.json` — **НЕ использует `task.ResultFilePath`** | ❌ **CRITICAL — потенциальный mismatch** |
| **Таймаут** | Нет механизма таймаута | `ProcessTimeoutMinutes = 180` (3ч), `timeoutCts.CancelAfter()` → `Process.Kill(true)` | ✅ **OK:** таймаут только на стороне Worker |
| **Retry** | Нет механизма retry | `MaxRetries = 5`, `RetryDelayBaseSeconds = 60`, exp backoff | ✅ **OK:** retry только на стороне Worker |
| **Классификация ошибок** | Просто `Result.Failed` | `ErrorClassifier.IsPermanentFailure` различает permanent/transient | ✅ **OK** |
| **Path traversal** | Только `File.Exists` + `.rvt` extension | `Path.GetFullPath()` + `_fileSystemRoot` + ReparsePoint check + extension whitelist | ⚠️ **AddIn может быть жёстче** |
| **Cancelled status** | `Cancelled` есть в enum, но **никогда не пишется** | Проверяет только `"done"`/`"failed"` — `"cancelled"` → `Invalid`+fallback на exit code | ⚠️ `cancelled` игнорируется обеими сторонами |
| **Атомарная запись** | `.tmp` → rename | `.tmp` → rename (в `CreateTaskFile`) | ✅ **Совпадает** |
| **Cleanup temp-файлов** | Не удаляет | `CleanupTempFiles` в `finally` + `FlushAndDeleteTempFiles` | ⚠️ **AddIn не чистит** `%TEMP%` |

### Что нужно исправить (приоритет)

#### 1. 🔴 CRITICAL — Синхронизация resultFilePath

**Проблема:** TelegramBot пишет task-файл с `ResultFilePath = Path.Combine(Path.GetTempPath(), $"result_{commandId}_{attemptToken}.json")`. Но `TryReadResultFile` конструирует путь **заново** по той же формуле, а не читает из `task.ResultFilePath`.

**Риск:** если формула рассинхронизируется (изменение в `CommandPreparer.GetTempFilePaths` без изменения `ProcessRunner.TryReadResultFile`), ResultFile не будет найден, Worker уйдёт в fallback на exit code.

**Исправление:** `TryReadResultFile` должен:
1. Сначала прочитать `task_{commandId}_{attemptToken}.json`
2. Взять `resultFilePath` из него
3. Читать ResultFile оттуда

#### 2. 🔴 CRITICAL — Добавить поля DTO

- `contractVersion: string?` в `TaskFile` (`CommandPreparer.CreateTaskFile`)
- `contractVersion: string = "0.1"` в `ResultFile`
- `errorDetails: string?` в `ResultFile`

#### 3. 🟠 HIGH — Поддержка "cancelled" статуса

Добавить `"cancelled"` в список распознаваемых статусов в `ProcessRunner.TryReadResultFile`:
```csharp
result.Status is not null
    && (result.Status.Equals("done", StringComparison.OrdinalIgnoreCase)
        || result.Status.Equals("failed", StringComparison.OrdinalIgnoreCase)
        || result.Status.Equals("cancelled", StringComparison.OrdinalIgnoreCase))
```

#### 4. 🟡 MEDIUM — Валидация CLI-аргументов

`WorkerCommandHandler.ResolveTaskFilePath` может валидировать формат аргументов:
- Ожидать минимум 5 аргументов (Revit.exe + `/command` + cmd + file + task)
- Проверять что `/command` на позиции 1
- Проверять что JSON-аргумент на позиции 4

#### 5. 🟢 LOW — Очистка temp-файлов

AddIn может удалять `%TEMP%\task_*.json` и `%TEMP%\result_*.json` после обработки
(Worker уже чистит их в `CleanupTempFiles`, но AddIn может оставлять при crash).

### Что НЕ требует изменений

- CLI-args формат — совместим ✅
- Timeout/retry — только на стороне Worker ✅
- Path traversal — Worker достаточно защищает ✅
- JSON casing — обе стороны camelCase ✅
- Атомарная запись — обе `.tmp` → rename ✅
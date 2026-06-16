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

## Как AddIn читает TaskFile

1. Revit запускается Worker-оркестратором с любыми CLI-аргументами. Worker может передавать путь к task-файлу через аргумент (в любом формате), но может не передавать.
2. `WorkerCommandHandler.ResolveTaskFilePath` сканирует `Environment.GetCommandLineArgs()` — берёт **первый существующий** аргумент, оканчивающийся на `.json`. Позиция аргумента не важна.
3. **Fallback для ручной отладки:** если ни один аргумент не является существующим `.json` — показывает `OpenFileDialog`.
4. `TaskFileParser.Parse` десериализует JSON, валидирует обязательные поля `commandText`, `filePath`, `resultFilePath`. `BimTaskExecutor.Execute` дополнительно валидирует: `contractVersion` (если указан — должен быть `"0.1"`), `filePath` (расширение `.rvt` + файл существует).
5. При отсутствии обязательных полей кидает `InvalidDataException` (ResultFile не пишется).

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

Единственные исключения:
1. Пользователь отменил выбор task-файла в диалоге (`OpenFileDialog` → `Cancel`). Тогда `Result.Cancelled` возвращается без записи. **Только** для manual debug.
2. **`task.ResultFilePath` пуст или null** — в этом случае AddIn пытается записать fallback в `result_error.json` в текущей рабочей директории. Если и это не удалось — запись молча игнорируется (Worker увидит таймаут).
3. **Запись в основной путь упала** (нет прав, диск заполнен, файл залочен) — AddIn пишет `resultFilePath + ".error.json"` рядом. Worker читает fallback-файл, если основной отсутствует.
4. **AddIn не может запуститься** (ошибка CLI, Revit crash до вызова хендлера) — Revit возвращает exit code ≠ 0, ResultFile не пишется. Это вне нашего контроля.

Подробности сценариев и manual reproduction — в [`WorkerBridge/ERROR_SCENARIOS.md`](WorkerBridge/ERROR_SCENARIOS.md).

## Как Worker трактует результат

| Ситуация | Поведение Worker |
|---------|-----------------|
| `result.status = "done"` | Команда выполнена успешно |
| `result.status = "failed"`, `resultFile` по основному пути | Команда провалилась, Worker может retry |
| `result.status = "failed"`, есть `resultFile.errorDetails` | Дополнительная диагностика для пользователя / dev-лога |
| `resultFile` по основному пути отсутствует, есть `.error.json` рядом | Worker читает fallback-файл, поведение как для `failed` |
| ResultFile отсутствует по таймауту (и нет fallback) | Worker считает попытку провалившейся, retry |
| Пользователь нажал Cancel в OpenFileDialog | AddIn вернул `Result.Cancelled`. **Только** при ручной отладке; в production-CLI Worker всегда передаёт task-файл |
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

## Реализация в RevitBIMFusion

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

## Аудит синхронизации с TelegramBot (M5.2, 2026-06-16)

> **Дата:** 2026-06-16
> **RevitBIMFusion:** `WorkerBridge/Core/Contracts.cs`
> **TelegramBot:** `TelegramBot.Core/Models/TaskFile.cs`, `TelegramBot.Core/Models/ResultFile.cs`

По результатам аудита выявлены следующие расхождения между реализациями контракта.

### TaskFile DTO

| Поле | RevitBIMFusion | TelegramBot | Статус |
|------|---------------|-------------|--------|
| `contractVersion` | `string?` с `[JsonPropertyName("contractVersion")]` | ❌ **Отсутствует** | ❌ **CRITICAL** |
| `commandId` | `int` с `[JsonPropertyName("commandId")]` | `int` `CommandId` (camelCase default) | ✅ |
| `commandText` | `string` с `[JsonPropertyName("commandText")]` | `string` `CommandText` | ✅ |
| `filePath` | `string` с `[JsonPropertyName("filePath")]` | `string` `FilePath` (required) | ✅ |
| `resultFilePath` | `string` с `[JsonPropertyName("resultFilePath")]` | `string` `ResultFilePath` (required) | ✅ |
| `options` | `JsonElement?` с `[JsonPropertyName("options")]` | `Dictionary<string, string>?` `Options` | ⚠️ Тип разный, но JSON совместим |

### ResultFile DTO

| Поле | RevitBIMFusion | TelegramBot | Статус |
|------|---------------|-------------|--------|
| `contractVersion` | `string` = "0.1" с `[JsonPropertyName("contractVersion")]` | ❌ **Отсутствует** | ❌ **CRITICAL** |
| `status` | `ResultStatus` enum (`Done`/`Failed`/`Cancelled`) с `JsonStringEnumConverter(camelCase)` | `string` `Status`, проверяет `"done"`/`"failed"` | ⚠️ `cancelled` не распознаётся, но для production OK |
| `errorMessage` | `string?` с `[JsonPropertyName("errorMessage")]` | `string?` `ErrorMessage` | ✅ |
| `errorDetails` | `string?` с `[JsonPropertyName("errorDetails")]` | ❌ **Отсутствует** | ❌ |
| `outputFiles` | `IReadOnlyList<string>` с `[JsonPropertyName("outputFiles")]` | `List<string>` `OutputFiles` | ✅ |

### Что нужно исправить в TelegramBot

1. **Добавить `contractVersion` в `TaskFile`** — `string?` с JSON-именем `"contractVersion"`. 
   - Если поле отсутствует — AddIn трактует как старый task-файл (совместимость).
   - Если поле присутствует и не `"0.1"` — AddIn возвращает `ResultFile.Failed("Unsupported contract version: ...")`.

2. **Добавить `contractVersion` в `ResultFile`** — `string` = `"0.1"` с JSON-именем `"contractVersion"`. 
   - Worker может в будущем проверять версию, чтобы не читать результат от устаревшего AddIn.

3. **Добавить `errorDetails` в `ResultFile`** — `string?` с JSON-именем `"errorDetails"`.
   - Опционально: заполняется только при неожиданных исключениях (stack trace).
   - Worker не обязан читать это поле, но может показывать пользователю для диагностики.

4. **Рассмотреть `ResultStatus` enum** — вместо `string` для `Status`. Сейчас функционально OK,
   но при добавлении `"cancelled"` в будущем понадобится обновить проверку.

### Что НЕ требует изменений

- `Options` type mismatch (`JsonElement?` vs `Dictionary<string, string>?`) — функционально совместимо,
  т.к. Worker пишет `{}` и никогда не заполняет. При появлении реальных опций — синхронизировать тип.
- JSON casing — обе стороны используют camelCase (явно или по умолчанию). ✅
- Атомарная запись — обе стороны используют `.tmp` → rename паттерн. ✅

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

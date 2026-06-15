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
  "commandId": 42,
  "commandText": "PDF",
  "filePath": "C:/Projects/building.rvt",
  "resultFilePath": "C:/Tasks/result_42_abc123.json",
  "options": {}
}
```

| Поле | Тип | Обязательное | Описание |
|------|-----|:---:|---------|
| `commandId` | `int` | ✅ | Уникальный ID команды на стороне Worker |
| `commandText` | `string` | ✅ | Тип команды: `PDF`, `DWG`, `NWC` (см. таблицу ниже) |
| `filePath` | `string` | ✅ | Абсолютный путь к `.rvt` файлу |
| `resultFilePath` | `string` | ✅ | Абсолютный путь куда AddIn **обязан** записать ResultFile |
| `options` | `JsonElement?` | ❌ | Расширяемый JSON с доп. параметрами. Исполнитель не читает (Worker пишет `{}`). Типизирован как `System.Text.Json.JsonElement?` чтобы не терять форму сложных JSON-объектов при десериализации. |

---

## ResultFile

AddIn записывает в путь `task.resultFilePath`.

```json
{
  "status": "done",
  "errorMessage": null,
  "outputFiles": ["C:/Export/Sheet-A1.pdf"]
}
```

```json
{
  "status": "failed",
  "errorMessage": "Document is not saved",
  "outputFiles": []
}
```

| Поле | Тип | Описание |
|------|-----|---------|
| `status` | `string` | `"done"` или `"failed"` |
| `errorMessage` | `string?` | Сообщение об ошибке. `null` при `done` |
| `outputFiles` | `string[]` | Пути к созданным файлам. Может быть пустым |

---

## Как AddIn читает TaskFile

1. Revit запускается Worker-оркестратором с любыми CLI-аргументами. Worker может передавать путь к task-файлу через аргумент (в любом формате), но может не передавать.
2. `WorkerCommandHandler.ResolveTaskFilePath` сканирует `Environment.GetCommandLineArgs()` — берёт **первый существующий** аргумент, оканчивающийся на `.json`. Позиция аргумента не важна.
3. **Fallback для ручной отладки:** если ни один аргумент не является существующим `.json` — показывает `OpenFileDialog`.
4. `TaskFileParser.Parse` десериализует JSON, валидирует обязательные поля `commandText`, `filePath`, `resultFilePath`.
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

**ResultFile пишется ВСЕГДА** при любом исходе выполнения команды (успех, ошибка, неизвестная команда).

Единственные исключения:
1. Пользователь отменил выбор task-файла в диалоге (тогда `Result.Cancelled` возвращается без записи).
2. `TaskFileParser.Parse` не прошёл валидацию (битый JSON, пустые `commandText`/`filePath`/`resultFilePath`) — исключение уходит в catch, ResultFile не пишется (см. таблицу ниже).
3. `executor.Execute` кинул НЕОЖИДАННОЕ исключение (не `ResultFile.Failed()`, а crash) — текущая реализация `WorkerCommandHandler` ловит исключение и возвращает `Result.Failed` **без записи ResultFile**. Worker видит таймаут.

> **⚠️ Техдолг:** пункты 2 и 3 означают, что Telegram Bot не получает уведомление об ошибке — только таймаут. Для безголового режима нужно всегда писать `ResultFile.Failed(...)`, даже при битом JSON или исключении исполнителя. Задача — в `ROADMAP.md`, M6.

## Как Worker трактует результат

| Ситуация | Поведение Worker |
|---------|-----------------|
| `result.status = "done"` | Команда выполнена успешно |
| `result.status = "failed"` | Команда провалилась, Worker может retry |
| ResultFile отсутствует по таймауту | Worker считает попытку провалившейся, retry |
| TaskFile не прошёл валидацию (битый JSON, пустые поля) | AddIn возвращает `Result.Failed`, ResultFile **не пишется**. Worker видит таймаут |
| AddIn не может запуститься (ошибка CLI, нет файла) | Revit возвращает exit code ≠ 0; ResultFile не пишется |

---

## Поддерживаемые команды (`commandText`)

| Значение | Описание | Статус |
|---------|---------|:------:|
| `PDF` | Экспорт листов в PDF | ✅ |
| `DWG` | Экспорт в AutoCAD DWG | ✅ |
| `NWC` | Экспорт в Navisworks NWC | ✅ |
| `IFC` | Экспорт в IFC | 🔜 план |
| `BIMDOC` | BIM-документация | 🔜 план |
| `CLASHREP` | Clash report | 🔜 план |
| `AUTORES` | Автоматическое разрешение коллизий | 🔜 план |

---

## Реализация в RevitBIMFusion

| Контракт | Класс / файл |
|---------|-------------|
| Чтение TaskFile | `TaskFileParser` — `WorkerBridge/Core/JsonIo.cs` |
| Запись ResultFile | `ResultFileWriter` — `WorkerBridge/Core/JsonIo.cs` |
| TaskFile DTO | `TaskFile` — `WorkerBridge/Core/Contracts.cs` |
| ResultFile DTO | `ResultFile` — `WorkerBridge/Core/Contracts.cs` |
| Интерфейс исполнителя | `IBimTaskExecutor` — `WorkerBridge/Core/IBimTaskExecutor.cs` |
| Production-исполнитель | `BimTaskExecutor` — `RevitBIMFusion/Infrastructure/Worker/BimTaskExecutor.cs` (делегирует в `ExportCoordinator`) |
| Хендлер команды | `WorkerCommandHandler` — `WorkerBridge/Commands/WorkerCommandHandler.cs` |
| Диспетчер | `WorkerDispatchedCommand` — `RevitBIMFusion/Commands/Dispatched/` |

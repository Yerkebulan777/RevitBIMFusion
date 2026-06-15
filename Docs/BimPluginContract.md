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
| `commandText` | `string` | ✅ | Тип команды: `PDF`, `DWG`, `NWC`, `IFC`, и др. |
| `filePath` | `string` | ✅ | Абсолютный путь к `.rvt` файлу |
| `resultFilePath` | `string` | ✅ | Абсолютный путь куда AddIn **обязан** записать ResultFile |
| `options` | `object` | ❌ | Расширяемый JSON с доп. параметрами. Сейчас Worker пишет `{}` |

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

1. Revit запускается Worker-ом с CLI-аргументами:  
   `Revit.exe /command "{CommandText}" "{FilePath}" "{TaskFilePath}"`
2. `WorkerCommandHandler.ResolveTaskFilePath` сканирует `Environment.GetCommandLineArgs()`, берёт первый существующий `*.json` аргумент.
3. Fallback для ручной отладки: если JSON не найден в аргументах — показывает `OpenFileDialog`.
4. `TaskFileParser.Parse` десериализует JSON, валидирует обязательные поля.

---

## Как AddIn пишет ResultFile

Атомарная запись через `.tmp` → rename:

1. Сериализует `ResultFile` в `{resultFilePath}.tmp`
2. Переименовывает в `resultFilePath` (перезаписывает существующий)

Это гарантирует, что Worker не прочитает частично записанный файл.

---

## Как Worker трактует результат

| Ситуация | Поведение Worker |
|---------|-----------------|
| `result.status = "done"` | Команда выполнена успешно |
| `result.status = "failed"` | Команда провалилась, Worker может retry |
| ResultFile отсутствует по таймауту | Worker считает попытку провалившейся, retry |
| AddIn вернул `Result.Cancelled` (пользователь нажал Cancel) | ResultFile не пишется; Worker трактует как таймаут |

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

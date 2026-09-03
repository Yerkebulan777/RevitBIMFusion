# Контракт BIM-плагинов

Эталон для `TelegramBot.Worker` ↔ Revit AddIn. **Версия:** 2026-09-03.

TaskFile передаётся через env `REVITBIMFUSION_TASK_FILE` (не через `/command` CLI).

## Соответствие эталону

| TelegramBot | RevitBIMFusion |
|-------------|----------------|
| `TaskFile.cs` / `ResultFile.cs` | `WorkerBridge/Core/Contracts.cs` |
| `CommandPreparer.cs`, `ProcessRunner.cs` | `WorkerBridge/Core/XmlIo.cs`, `WorkerCommandHandler.cs` |
| XSD в Worker | `Docs/TaskFile.schema.xsd`, `Docs/ResultFile.schema.xsd` |

Изменения контракта — синхронно: C#, XSD, этот документ, Worker.

## TaskFile

Worker создаёт файл в `TaskDirectory` до запуска Revit. Схема: [TaskFile.schema.xsd](TaskFile.schema.xsd).

```xml
<taskFile>
  <commandId>42</commandId>
  <commandText>PDF</commandText>
  <filePath>C:/Projects/building.rvt</filePath>
  <resultFilePath>C:/Tasks/result_building_42.xml</resultFilePath>
  <options />
</taskFile>
```

| Поле | Тип | Обяз. | Описание |
|------|-----|:-----:|----------|
| `commandId` | int | нет | correlationId для Worker |
| `commandText` | string | да | Канонически: `PDF`, `DWG`, `NWC`, `IFC`, `DATA`, `RESAVE` (регистр не важен) |
| `filePath` | string | да | Абс. путь к `.rvt`. AddIn открывает сам: Audit, detach |
| `resultFilePath` | string | да | Куда записать ResultFile. AddIn не вычисляет путь |
| `options` | element | нет | Зарезервировано, сейчас пусто |

**Инвариант:** нет частичного успеха — первая ошибка → `failed`, экспорт прерывается (`SheetExportService`). PDF/DWG: `printed/exported < valid` → `failed` до merge/переноса файлов; в `errorMessage` — сколько валидных, сколько готово и почему не хватает.

## ResultFile

Атомарная запись по `taskFile/resultFilePath`. Схема: [ResultFile.schema.xsd](ResultFile.schema.xsd).

```xml
<resultFile>
  <status>done</status>
  <outputFiles>C:/Export/building.pdf</outputFiles>
  <executionTimeMilliseconds>1234</executionTimeMilliseconds>
</resultFile>
```

| Поле | Описание |
|------|----------|
| `status` | `done` / `failed` / `cancelled` |
| `errorMessage` | Короткое для пользователя: `{полный путь к .rvt}: {категория} — {причина}` |
| `warningMessage` | При `done`: предупреждение (напр. удалены недействительные связи); формат как у `errorMessage` |
| `errorDetails` | Stack trace |
| `outputFiles` | **Одна строка** — файл (PDF/NWC/IFC/DATA), папка (DWG) или исходный `.rvt` (RESAVE) |
| `executionTimeMilliseconds` | Все статусы |

Fresh skip: выход новее RVT и ≤30 дней → `done` без повторного экспорта. Не применяется к `RESAVE`.

## Revit Startup Handoff

```
Revit.exe /language RUS   # русская локаль UI/API; без контрактных CLI-аргументов (/command и т.п.)
REVITBIMFUSION_TASK_FILE=C:\...\task_42.xml   # per-process env
```

Worker **обязан** запускать процесс с `/language RUS` (русская версия Revit). Иначе расходятся локализованные имена видов/листов, строки API и поведение экспорта.

Flow:

1. `OnStartup` читает env (абс. путь, `.xml`, exists)
2. `ExternalEvent` + one-shot `Idling` (не запуск Worker из `Idling` — блокировка `ActiveView`)
3. `WorkerEventHandler.Execute` → `WorkerCommandHandler`
4. Команда из `commandText`, не из env
5. Headless: ResultFile → delete task → close Revit

`.rvt` только в TaskFile XML, не в process args. Ручной Worker — file picker fallback.

## TaskDirectory

Общая директория обмена (не `%TEMP%`). Дефолты могут различаться (`TelegramBot` vs `RevitBIMFusion`) — путь всегда абсолютный в TaskFile/ResultFile.

Atomic write: `{path}.tmp` → rename. TaskFile удаляет AddIn (headless, после ResultFile). ResultFile удаляет Worker после чтения.

## Crash-handling (AddIn)

`UnhandledException` / `UnobservedTaskException` → log → flush → headless kill. Worker видит отсутствие ResultFile → retry policy.

## Kill-семантика (AddIn)

Revit завершается **только в headless** (процесс запущен оркестратором с `REVITBIMFUSION_TASK_FILE`). При ручном запуске команды экспорта процесс **не убивается**:

| Запуск | Путь | Kill |
|--------|------|:----:|
| Headless (env `REVITBIMFUSION_TASK_FILE`) | `WorkerEventHandler` → `WorkerCommandHandler.Execute(isHeadless: true)` | да, после ResultFile |
| Ручной Worker (file picker, env отсутствует) | `TaskFilePathResolver.TryResolve` → `isHeadless: false` | нет |
| Ribbon «EXPORT» (PDF/DWG/NWC/IFC/DATA) | `ExportCommandHandler` → `ExportCoordinator` напрямую | нет |

Режим определяется только по наличию env-переменной (`TaskFilePathResolver.TryResolve`). Crash-handlers (`OnUnhandledException` / `LogUnobservedTaskException`) убивают процесс также только headless; в интерактиве — flush логов (и `SetObserved` для unobserved), Revit остаётся живым.

Исключение: `AbortOnIncompleteDeploy` — неполная установка add-in закрывает Revit и в интерактиве, но до этого показывает `TaskDialog` с причиной.

## Worker ↔ ResultFile

| Условие | Итог |
|---------|------|
| `status=done` | Done |
| `status=failed` | Failed / retry |
| `status=cancelled` | Failed, no retry |
| Битый XML / нет result (Revit) | Failed / retry |
| Таймаут | Kill process, Failed |

## Команды

Поддерживаемые `commandText` (Worker / TaskFile):

| Команда | Статус |
|---------|--------|
| `PDF` | supported |
| `DWG` | supported |
| `NWC` | supported |
| `IFC` | supported |
| `DATA` | supported |
| `RESAVE` | supported |
| `BIMDOC`, `CLASHREP`, `AUTORES` | planned |

Разбор: `WorkerCommandHandler.ResolveCommand` ищет `IWorkerCommand` с совпадающим `CommandText` (`StringComparison.OrdinalIgnoreCase`). Неизвестный код → `Unsupported command.`, permanent failure.

### RESAVE

Приводит `.rvt` в порядок: открывает с аудитом и отсоединением от центральной, затем пересохраняет как **новую центральную модель** со сжатием (`SaveAsOptions.Compact`, `WorksharingSaveAsOptions.SaveAsCentral`) по тому же `filePath` — суффикс `_отсоединено` в имя файла не попадает. Для файла без общего доступа сжатие выполняется без `SaveAsCentral`.

- Fresh skip **не применяется**: команда выполняется всегда, отдельного выходного артефакта для сравнения дат нет.
- `outputFiles` = `taskFile/filePath` (тот же `.rvt`).
- `options` не используются.

Auto-dimension — только ribbon, **не** в Worker / TaskFile.

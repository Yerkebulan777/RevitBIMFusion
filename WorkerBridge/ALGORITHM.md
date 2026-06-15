# WorkerBridge Algorithm

## Контракт BIM-плагинов

Этот модуль реализует обмен **`TaskFile` ↔ `ResultFile`** с внешним Worker-оркестратором.
Полная спецификация контракта — в репозитории `TelegramBot`:

- [`TelegramBot/Docs/BimPluginContract.md`](https://github.com/) — внешний контракт между Worker и BIM-исполнителем
- [`TelegramBot/Docs/ExecutionAlgorithm.md`](https://github.com/) — очередь и статусы команд на стороне Worker
- [`TelegramBot/AGENTS.md`](https://github.com/) — архитектура Worker / BimLib

Краткая суть: Worker кладёт в `task_{CommandId}_{AttemptToken}.json` поля `commandId / commandText / filePath / resultFilePath / options`,
исполнитель читает файл, выполняет команду, атомарно пишет `ResultFile` (`status: done|failed`) в путь из `task.resultFilePath`.

> **⚠️ Критично:** Worker — источник истины для `resultFilePath`. AddIn обязан использовать именно его,
> а не выводить собственный путь. Иначе Worker не найдёт результат.

---

## ⚠️ CRITICAL: Universal Code Requirement

**ВЕСЬ код в этом модуле ДОЛЖЕН быть совместим с ОБЕИМИ платформами: .NET Framework 4.8 И .NET 8.0-windows**

- ✅ Используйте условную компиляцию (`#if NET5_0_OR_GREATER`) только когда API платформ различаются
- ✅ Тестируйте на обеих конфигурациях: `Debug.R23` (net48) и `Debug.R25` (net8.0-windows)
- ❌ Никогда не используйте API эксклюзивные для .NET 8.0 без защиты условной компиляцией

---

## Поток команды

### Production (AddIn запущен Worker-оркестратором)
1. Worker запускает Revit с CLI-аргументами: `Revit.exe /command "{CommandText}" "{FilePath}" "{TaskFilePath}"`.
2. Revit подгружает AddIn; пользователь/Worker не взаимодействует с UI.
3. `WorkerCommandHandler.ResolveTaskFilePath` сканирует `Environment.GetCommandLineArgs()`,
   находит первый существующий `*.json` — это и есть task-файл. (Revit API в актуальных
   версиях не отдаёт сырую командную строку через `Application.Arguments`, поэтому
   используется BCL-метод — он одинаково работает на .NET Framework 4.8 и .NET 8.0.)
4. `TaskFileParser.Parse` десериализует `TaskFile` с обязательной проверкой `commandText`, `filePath`, `resultFilePath`.
5. `MockBimTaskExecutor` (или production-исполнитель, зарегистрированный в DI) выполняет команду.
6. `ResultFileWriter.Write` атомарно пишет `ResultFile` в `task.resultFilePath` (`.tmp` → rename).
7. `Result`/`ErrorMessage` возвращаются диспетчеру; Revit завершает процесс с exit code `0` при `done`.

### Manual debug (пользователь нажал кнопку риббона "Worker")
1. Кнопка риббона запускает `WorkerDispatchedCommand` без CLI-аргументов.
2. `ResolveTaskFilePath` не находит JSON в `Environment.GetCommandLineArgs()` → показывает `OpenFileDialog`.
3. Дальше тот же поток, что и в production, начиная с шага 4.

---

## Компоненты

- **WorkerBridgeModule** — `static RegisterServices(IServiceCollection)`. Регистрирует mock-исполнитель
  как singleton (без состояния) и хендлер как scoped (живёт в рамках одной команды).
- **TaskFile** (`Core/Contracts.cs`) — входной DTO. Поля: `commandId`, `commandText`, `filePath`,
  `resultFilePath`, `options: JsonElement?`. Последнее типизировано как `JsonElement?`, чтобы
  принимать любой JSON (контракт оставляет поле под будущее расширение, сейчас Worker пишет `{}`).
- **ResultFile** (`Core/Contracts.cs`) — выходной DTO. Поля: `status` (`"done"`/`"failed"`),
  `errorMessage`, `outputFiles`. Фабрики `Done()` / `Failed(message)`.
- **TaskFileParser** (`Core/JsonIo.cs`) — десериализация + валидация обязательных полей.
- **ResultFileWriter** (`Core/JsonIo.cs`) — атомарная запись: `result.tmp` → `File.Move` с
  overwrite (на NET5+) или Delete+Move (на net48).
- **MockBimTaskExecutor** (`Core/MockBimTaskExecutor.cs`) — dev-mock. Случайная задержка 30-300s
  и ~20% сбоев с фейковыми сообщениями. **Не использовать в production** — блокирует UI-поток Revit.
- **WorkerCommandHandler** (`Commands/WorkerCommandHandler.cs`) — реализация `ICommandHandler`.
  Резолвится через DI, инжектит `MockBimTaskExecutor` и `ILoggerFactory`. Содержит бизнес-логику
  потока выше.
- **WorkerDispatchedCommand** (`RevitBIMFusion/Commands/Dispatched/`) — обёртка
  `DispatchedRevitCommand<WorkerCommandHandler>`, зарегистрирована на риббоне.

---

## Соответствие контракту `BimPluginContract.md`

| Требование контракта | Реализация | Статус |
|----------------------|------------|--------|
| `task.commandId` (int) | `TaskFile.CommandId` | ✅ |
| `task.commandText` (string) | `TaskFile.CommandText` | ✅ |
| `task.filePath` (string) | `TaskFile.FilePath` | ✅ |
| `task.resultFilePath` (string) | `TaskFile.ResultFilePath` | ✅ |
| `task.options` (extensible JSON) | `TaskFile.Options: JsonElement?` | ✅ (fixed: было `string?`) |
| `result.status` = `"done"`/`"failed"` | `ResultFile.Status` | ✅ |
| `result.errorMessage` | `ResultFile.ErrorMessage` | ✅ |
| `result.outputFiles` | `ResultFile.OutputFiles` | ✅ |
| Исполнитель пишет в `task.resultFilePath` (а не в свой путь) | `ResultFileWriter.Write(task.ResultFilePath, ...)` | ✅ (fixed: было `ResolveResultPath` от имени task-файла) |
| Атомарная запись result (`.tmp` → rename) | `ResultFileWriter` | ✅ |
| AddIn читает task из CLI-аргументов | `ResolveTaskFilePath` сканирует `Environment.GetCommandLineArgs()` | ✅ (fixed: раньше был только `OpenFileDialog`) |
| Fallback на `OpenFileDialog` для manual debug | `PromptForTaskFile` при пустых аргументах | ✅ |
| AddIn зарегистрирован в `.sln` | `WorkerBridge` в `RevitBIMFusion.sln` под `Modules` | ✅ (fixed: старый модуль был только в `<ProjectReference>`) |
| Модуль имеет `ALGORITHM.md` со ссылкой на контракт | Этот файл | ✅ (new) |

---

## Архитектура

- **DI:** `WorkerBridgeModule.RegisterServices` — единственная точка регистрации.
  Никаких `IServiceModule` или runtime-discovery, как в остальном решении.
- **Handler pattern:** `WorkerCommandHandler : ICommandHandler`. Диспетчер
  `DispatchedRevitCommand<THandler>` создаёт scope, резолвит хендлер, передаёт `CommandContext`,
  перехватывает исключения и копирует результат в буфер обмена при `[CopyResultToClipboard]`.
- **Mock vs production:** `MockBimTaskExecutor` зарегистрирован в DI. Замена на
  production-исполнитель (например, `RevitExportBimTaskExecutor` поверх `ExportCoordinator`)
  делается одной строкой в `WorkerBridgeModule.RegisterServices` — контракт `TaskFile/ResultFile`
  при этом не меняется.

---

## Обработка ошибок

- **Парсинг task-файла** — `TaskFileParser.Parse` бросает `InvalidDataException` при
  отсутствии обязательных полей. Хендлер ловит в `catch (Exception)`, логирует и возвращает
  `Result.Failed` + `Failed: {message}`.
- **Исполнение** — исключение из `executor.Execute(task)` тоже ловится хендлером,
  `Result.Failed`. result-файл не пишется — Worker по таймауту retry-ит.
- **Запись result-файла** — отдельный `try/catch` вокруг `ResultFileWriter.Write`. При сбое
  записи Worker по таймауту увидит отсутствующий result-файл и retry-ит (поведение описано
  в `BimPluginContract.md` → «Как Worker трактует результат»).
- **Cancel** — если `ResolveTaskFilePath` вернул `null` (пользователь нажал Cancel в диалоге),
  хендлер возвращает `Result.Cancelled` без записи result-файла. Worker в этом случае не должен
  видеть эту команду как failed (это локальная отмена, не server-side failure).

---

## Технические особенности

- `JsonElement?` для `TaskFile.Options` поддерживается `System.Text.Json` начиная с .NET Core 3.0
  и .NET Standard 2.1, что покрывает оба таргета (net48 + net8.0-windows).
- `File.Move(string, string, bool)` с `overwrite: true` доступен только в .NET 5+;
  для net48 используется пара `File.Delete` + `File.Move` под `#if NET5_0_OR_GREATER`.
- `Environment.GetCommandLineArgs()` — единственный кросс-версионный способ получить
  CLI-аргументы Revit-процесса. Первый элемент — путь к `Revit.exe`, остальные — аргументы.
  Для надёжного парсинга task-файла мы сканируем все токены (кроме `args[0]`) и берём
  первый существующий `*.json` — это устойчиво к изменениям порядка аргументов со стороны Worker.
- `OpenFileDialog` требует `UseWPF=true` в `.csproj` (как и в старом `TelegramBotBridge`).

---

## Что в плане

- Заменить `MockBimTaskExecutor` на production-исполнитель, делегирующий в
  `ExportModule.ExportCoordinator` по `commandText` (`PDF`/`DWG`/`IFC`/`NWC`/...).
- Ввести `IBimTaskExecutor` с реализациями `Mock` и `Export`, чтобы переключение
  шло через конфиг, а не правку DI-регистрации.
- Добавить unit-тесты на `TaskFileParser` / `ResultFileWriter` (golden JSON, atomic write на
  файл, который уже существует).
- Поддержать `BIMDOC`, `CLASHREP`, `AUTORES` (`AUTORES` → внешний Python-скрипт по контракту).

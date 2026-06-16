# WorkerBridge Algorithm

> **Контракт BIM-плагинов:** [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md)  
> **Структура, компоненты, DI:** [`WorkerBridge/AGENTS.md`](AGENTS.md)

---

## Поток команды

### Production (AddIn запущен Worker-оркестратором)
1. Worker запускает Revit с CLI-аргументами: `Revit.exe /command "{CommandText}" "{FilePath}" "{TaskFilePath}"`.
2. Revit подгружает AddIn; пользователь/Worker не взаимодействует с UI.
3. `WorkerCommandHandler.ResolveTaskFilePath` сканирует `Environment.GetCommandLineArgs()`,
   находит первый существующий `*.json` — это и есть task-файл.
4. `TaskFileParser.Parse` десериализует `TaskFile` с обязательной проверкой `commandText`, `filePath`, `resultFilePath`.
5. `IBimTaskExecutor.Execute` (BimTaskExecutor → ExportCoordinator) выполняет команду.
6. `ResultFileWriter.Write` атомарно пишет `ResultFile` в `task.resultFilePath` (`.tmp` → rename).

### Manual debug (кнопка риббона "Worker")
1. `ResolveTaskFilePath` не находит JSON в `Environment.GetCommandLineArgs()` → показывает `OpenFileDialog`.
2. Дальше тот же поток, начиная с шага 4.

---

## Обработка ошибок

- **Парсинг task-файла** — `TaskFileParser.Parse` бросает `InvalidDataException` при отсутствии обязательных полей. Внешний `try/catch` в `WorkerCommandHandler.Execute` ловит исключение, формирует `ResultFile.Failed("AddIn failed: {ex.Message}", ex.ToString())` со stack trace в `ErrorDetails` и записывает через `ResultFileWriter.WriteSafe` (fallback на `.error.json` рядом). Worker **всегда** видит структурную ошибку, не таймаут.
- **Исполнение** — `BimTaskExecutor` возвращает `ResultFile.Failed(message)` при штатных ошибках (неизвестная команда, сбой экспорта) → ResultFile пишется ✅. Если `executor.Execute` кинул НЕОЖИДАННОЕ исключение — внешний `try/catch` перехватывает его, формирует `ResultFile.Failed("AddIn failed: {ex.Message}", ex.ToString())` и записывает в `task.ResultFilePath` ✅.
- **Запись result-файла** — `ResultFileWriter.WriteSafe` гарантирует запись: основной путь → fallback `{resultFilePath}.error.json` рядом → fallback `result_error.json` в CWD. При полном провале — `LogError` с диагностикой. Worker в худшем случае получает fallback-файл, **не таймаут**.
- **Cancel** — `ResolveTaskFilePath` вернул `null` (пользователь нажал Cancel в `OpenFileDialog`) → `Result.Cancelled` без записи result-файла. **Только** при ручной отладке; в production-CLI Worker всегда передаёт task-файл.

> **Гарантия:** `try/finally` в `WorkerCommandHandler.Execute` обеспечивает, что `ResultFileWriter.WriteSafe` вызывается при ЛЮБОМ исходе, кроме `Result.Cancelled` (manual debug). Это закрывает M5.1 (CRITICAL) — Telegram Bot больше не получает таймауты при ошибках парсинга или executor-крашах.

### Ошибки экспорта для Telegram

> Правила накопления ошибок (`SheetName == null`, `StringBuilder`, per-sheet ошибки DWG) — [`ExportModule/AGENTS.md → Ключевые правила`](../ExportModule/AGENTS.md).

`ExportModule` передаёт штатные ошибки экспорта в `ExportResult.Failure(message)`, а `BimTaskExecutor` записывает этот текст в `ResultFile.Failed(message)`.

- Для экспорта листов пустой, отсутствующий или состоящий только из пробелов `SheetName` — ошибка, а не предупреждение.
- Такие ошибки должны быть накоплены в `StringBuilder` вместе с другими ошибками операции и переданы одним сообщением.
- Сообщение по пустому `SheetName` должно содержать контекст листа, минимум `SheetNumber`, чтобы Telegram Bot мог показать пользователю, какой лист нужно исправить.

### ✅ Закрыто (M5.1, 2026-06-16): ошибки доходят до Telegram

Внешний `try/catch` в `WorkerCommandHandler.Execute` гарантирует запись `ResultFile` при ЛЮБОМ исходе. Manual reproduction для 6 сценариев (success, unknown command, executor crash, битый JSON, пустой `resultFilePath`, недоступный primary path) — в [`Docs/WorkerBridge/ERROR_SCENARIOS.md`](../Docs/WorkerBridge/ERROR_SCENARIOS.md). Поле `ErrorDetails` в `ResultFile` DTO (см. [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md)) несёт полный stack trace при неожиданных исключениях.

---

## Технические особенности

- `JsonElement?` для `TaskFile.Options` — `System.Text.Json` на net48 + net8.0-windows.
- `File.Move(src, dst, overwrite: true)` — только .NET 5+; для net48 `Delete + Move` под `#if NET5_0_OR_GREATER`.
- `Environment.GetCommandLineArgs()` — единственный кросс-версионный способ получить CLI-аргументы. Сканируем все токены (кроме `args[0]`) и берём первый существующий `*.json`.
- `OpenFileDialog` требует `UseWPF=true` в `.csproj`.

---

## Что в плане

- Поддержать команды `IFC`, `BIMDOC`, `CLASHREP`, `AUTORES`.
- Ввести переключение исполнителя через конфиг (не правку DI).
- Версионирование контракта (`contractVersion` в TaskFile/ResultFile).

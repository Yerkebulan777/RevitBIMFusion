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

- **Парсинг task-файла** — `TaskFileParser.Parse` бросает `InvalidDataException` при отсутствии обязательных полей. Хендлер ловит, логирует, возвращает `Result.Failed`. ⚠ **ResultFile не пишется** — Worker видит таймаут.
- **Исполнение** — `BimTaskExecutor` возвращает `ResultFile.Failed(message)` при штатных ошибках (неизвестная команда, сбой экспорта) → ResultFile пишется ✅. Если `executor.Execute` кинул НЕОЖИДАННОЕ исключение — catch возвращает `Result.Failed` без записи ResultFile ⛔.
- **Запись result-файла** — отдельный `try/catch` вокруг `ResultFileWriter.Write`. При сбое записи — Worker retry по таймауту.
- **Cancel** — `ResolveTaskFilePath` вернул `null` (пользователь нажал Cancel) → `Result.Cancelled` без записи result-файла.

### Ошибки экспорта для Telegram

`ExportModule` передаёт штатные ошибки экспорта в `ExportResult.Failure(message)`, а `BimTaskExecutor` записывает этот текст в `ResultFile.Failed(message)`.

- Для экспорта листов пустой, отсутствующий или состоящий только из пробелов `SheetName` — ошибка, а не предупреждение.
- Такие ошибки должны быть накоплены в `StringBuilder` вместе с другими ошибками операции и переданы одним сообщением.
- Сообщение по пустому `SheetName` должно содержать контекст листа, минимум `SheetNumber`, чтобы Telegram Bot мог показать пользователю, какой лист нужно исправить.

### ⚠ Техдолг: ошибки не доходят до Telegram

В текущей реализации есть 3 сценария, где ошибка НЕ записывается в ResultFile:

1. **Битый JSON / ошибка валидации TaskFile** — `TaskFileParser.Parse` кидает исключение → catch → `Result.Failed` без записи. Telegram видит таймаут.
2. **Неожиданное исключение в executor.Execute** — catch → `Result.Failed` без записи. Telegram видит таймаут.
3. **JSON не найден в CLI-аргументах** — в безголовом режиме `OpenFileDialog` не нужен. Сейчас возвращается `Result.Cancelled` без записи.

**Что нужно сделать:** переписать `WorkerCommandHandler` так, чтобы ResultFile писался ВСЕГДА — даже при битом JSON (рядом с task-файлом) и при исключении исполнителя (в `task.ResultFilePath`). Задача — в `ROADMAP.md`, M6.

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

# 01 — Архитектура диспатча RESAVE

Type: grilling
Status: resolved

## Question

Как `WorkerCommandHandler` должен диспатчить команду `RESAVE`?

Сейчас `CheckFreshResult` делает `Enum.TryParse<ExportType>` — неизвестный код → permanent failure.
Варианты расширения:

**A. Расширить `WorkerCommandHandler`** — добавить ветку `else if (commandText == "RESAVE")` и передать выполнение новому `ResaveExecutor`. `ExportType` не трогать.

**B. Обобщить диспатч** — ввести `IWorkerCommand` / `ICommandExecutor` и зарегистрировать оба (Export + Resave) в `AppServices`. `WorkerCommandHandler` резолвит по `commandText`.

**C. Отдельный `ExternalEvent` handler** — новый `ResaveEventHandler` параллельно с `WorkerEventHandler`. Env-переменная одна, диспатч по `commandText` внутри нового handler.

Ключевые вопросы:
- Насколько вероятно появление третьей headless-команды (не экспорт, не resave)? Если высока — вариант B.
- Готовы ли к рефакторингу `WorkerCommandHandler` сейчас или предпочесть минимальную дельту?

## Answer

Вариант **B**: ввести `IWorkerCommand` (или `ICommandExecutor`), зарегистрировать Export + Resave в `AppServices`, `WorkerCommandHandler` резолвит по `commandText`-строке. `WorkerBridge` не знает о конкретных модулях.
`Regenerate()` вместо `Thread.Sleep(1000)` — sleep в потоке Revit API нежелателен.

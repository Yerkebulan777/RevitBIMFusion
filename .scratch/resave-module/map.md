# Wayfinder Map: ResaveModule

## Destination

Спецификация нового Worker-only модуля `ResaveModule` с командой `RESAVE`:
открыть `.rvt` с Audit + Detach, подождать 1 с, пересохранить как новый Workshared Central (Compact) под исходным именем файла (без суффикса `_отсоединено`), вернуть ResultFile.
Дельта контракта (`BimPluginContract.md`, XSD) и `AGENTS.md` модуля входят в destination.
Telegram-бот и WorkerBridge-рефакторинг — за рамками этой карты.

## Notes

- Скилл: `grilling`, `domain-modeling`
- WorkerBridge: `TaskExecutor` сейчас жёстко завязан на `ExportCoordinator`. Нужно решить, как развязать или переиспользовать.
- `commandText` нового слота: `RESAVE` (не в `ExportType` — отдельный тип/диспатч).
- Revit SaveAs API: `Document.SaveAs(ModelPath, SaveAsOptions)` — `SaveAsOptions.OverwriteExistingFile = true`, compact через опции worksharing.
- Суффикс detach: `_отсоединено` (код в `FilePathHelper`).
- Бот — не в этом репо; контракт — только RevitBIMFusion.

## Decisions so far

- [01 — Архитектура диспатча RESAVE](issues/01-dispatch-architecture.md): вариант B — `IWorkerCommand` интерфейс, диспатч по `commandText` в `AppServices`; `WorkerBridge` не зависит от конкретных модулей; `Regenerate()` вместо sleep.
- [03 — Fresh-skip для RESAVE](issues/03-fresh-skip.md): без skip — всегда выполнять; `outputFiles` = исходный путь к `.rvt`.

## Not yet specified

- Как диспатчит новый `commandText`: через существующий `WorkerCommandHandler` (нужно расширить диспатч мимо `ExportType`) или отдельный handler?
- Нужен ли `IsFreshOutputAvailable`-skip для `RESAVE` (аналог экспорта)?
- Compact workshared central: точный API (`SaveAsOptions` + `WorksharingSaveAsOptions`)?
- Нужен ли wait именно 1 секунду или достаточно `document.Regenerate()`?

## Out of scope

- Ribbon-кнопка для `RESAVE`
- Telegram-бот / CommandPreparer
- WorkerBridge крупный рефакторинг (разделение на два проекта)

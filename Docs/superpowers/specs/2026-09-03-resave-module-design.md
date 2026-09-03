# ResaveModule Design (команда `RESAVE`)

> **Статус: реализовано.** Осталась ручная проверка в Revit 2023 (см. Verification).
>
> **Plan:** `Docs/superpowers/plans/2026-09-03-resave-module.md`

## Goal

Привести `.rvt` в порядок headless-режимом: открыть с аудитом и отсоединением от центральной,
пересохранить как новую центральную модель со сжатием под исходным именем файла.

## Previous behavior

`WorkerCommandHandler.CheckFreshResult` парсил `commandText` через `Enum.TryParse<ExportType>` —
любой код вне `ExportType` давал `Unsupported command.` и permanent failure. Headless-команда,
не являющаяся экспортом, была невыразима.

## Chosen design

### Диспатч

`WorkerBridge/Core/IWorkerCommand.cs` вводит seam:

```csharp
public interface IWorkerCommand
{
    string CommandText { get; }
    PreparedWorkerCommand Prepare(UIApplication application, TaskFile task);
}

public sealed record PreparedWorkerCommand(string ModelName, Func<ResultFile> Run);
```

`Prepare` отделён от `Run`, потому что имя файла лога должно быть известно **до** выполнения:
`WorkerCommandHandler` вызывает `Prepare`, затем `LogManager.Initialize(prepared.ModelName, …)`,
и только потом `Run()`. Fresh-skip не отдельное поле результата — команда со свежим выходом
возвращает `Run`, немедленно отдающий `ResultFile.Done`; лог о пропуске пишется в `Prepare`.

`WorkerCommandHandler` резолвит команду перебором по `CommandText`
(`StringComparison.OrdinalIgnoreCase`) и не знает ни `ExportType`, ни модулей. Регистрация —
явный массив в `AppServices.Initialize()`. Реализации: `ExportWorkerCommand` (по одной на
`ExportType`) и `ResaveWorkerCommand`.

Интерфейс выбран вместо ветки `if (commandText == "RESAVE")` осознанно: слот headless-команд
рассчитан на расширение, точечную ветку пришлось бы переписывать на третьей команде.

### Выполнение

`DocumentResaver.Resave`: `Application.OpenDocumentFile(modelPath, RevitFileHelper.CreateAuditDetachOptions())`
→ `document.SaveAs(modelPath, options)` → `ResultFile.Done(filePath)`.

- `OpenDocumentFile` вместо `OpenAndActivateDocument`: пересохранение не обращается к видам,
  активация документа в UI не нужна.
- Ожидания перед `SaveAs` нет. `OpenDocumentFile` синхронный, документ загружен полностью.
  `Thread.Sleep(1000)` из исходной формулировки — блокировка потока Revit API без гарантий;
  `Regenerate()` тоже отвергнут: он требует открытой транзакции, то есть изменил бы модель ради
  синхронизации, которая уже обеспечена.
- Опции: `SaveAsOptions { OverwriteExistingFile = true, Compact = true }`, плюс
  `SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true })` **только** при
  `document.IsWorkshared` — для single-user файла `SaveAsCentral` бросает исключение.
- Путь сохранения — исходный `filePath` из TaskFile. Суффикс `_отсоединено`, который Revit даёт
  detached-документу, в имя файла не попадает, потому что `SaveAs` получает исходный `ModelPath`.
- Общие `OpenOptions` (Audit + `DetachAndPreserveWorksets` + все рабочие наборы) вынесены
  в `RevitFileHelper.CreateAuditDetachOptions()` и переиспользуются `TaskExecutor`.

### Fresh-skip и результат

`RESAVE` не имеет fresh-skip: семантика — «привести файл в порядок», выполняется всегда.
Отдельного выходного артефакта для сравнения дат нет. `ResultFile.outputFiles` = исходный
`filePath` из TaskFile.

## Размещение кода

Отдельный проект `ResaveModule` не заводился: команда — два файла headless-glue, симметричных
`ExportWorkerCommand`, и живёт в `WorkerBridge`. Seam `IWorkerCommand` позволяет вынести её
в отдельный модуль позже без правок `WorkerCommandHandler`. Обоснование — тикет 05 плана.

## Explicit non-goals

- Не добавлять ribbon-кнопку: команда headless-only.
- Не менять Telegram-бот и `CommandPreparer` — они в другом репозитории.
- Не расширять `ExportType` значением `RESAVE`: это не экспорт.
- Не вводить `options` (например, `compact=false`) — сжатие есть смысл команды, а не переключатель.
- Не менять `MaximumBackups` и `OpenWorksetsDefault`: команда не должна переписывать
  настройки исходного файла.

## Verification

Изменения не покрываются тестами: `AutoDimensionModule.Tests` тестирует только логику без Revit API,
а `Document.SaveAs` с worksharing без Revit не воспроизводится.

Требуется:

1. Сборка `Debug.R19`, `Debug.R23`, `Debug.R26`.
2. Ручной прогон в Revit 2023: TaskFile с `commandText = RESAVE` на центральной модели —
   ожидается `status=done`, `outputFiles` = исходный путь, файл остаётся центральной моделью
   и уменьшается в размере.
3. Регрессия экспорта: TaskFile с `commandText = PDF` — поведение и fresh-skip не изменились.

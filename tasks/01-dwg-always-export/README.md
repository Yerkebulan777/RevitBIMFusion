# DWG: повторный экспорт без проверки актуальности

Дата: 2026-11-04. Статус: спецификация; код ещё не изменён.

> Требует повторной сверки перед исполнением. База ниже сохранена как история требования. В текущем Worker временная копия RVT не создаётся и `temporaryDirectoryPath` не записывается; DWG использует `OutputFreshness.IsFreshWithManifest`, а не только пустой маркер. Упоминания TEMP RVT и `TemporaryDirectoryPath` в исходных тикетах не описывают текущий код. При исполнении соблюдайте STOP и актуализируйте затронутый тикет по подтверждённым исходникам; данный пакет не реализован этой очисткой документов.

## Цель и база

Worker всегда экспортирует DWG заново. Итог содержит только файлы текущего запуска. Обнаруженное изменение основного RVT во время запуска запрещает успешный результат.

- Репозиторий: `Yerkebulan777/RevitBIMFusion`.
- Базовая ветка: `master`.
- Базовый коммит: `0df753f35787d094b058ab8795f48722941eb92a`.
- Исходники проверены через GitHub на этом коммите. Локальный checkout недоступен в среде автора.
- GitNexus использовал индекс `71bac942595e201724a3a6ca6d2b07e877fb7600`, отставший на один коммит. Сигнатуры сверены с GitHub. Исполнитель обновляет индекс перед анализом влияния.
- Владелец разрешил повторный экспорт при каждом запуске и утвердил три тикета.

До начала сравните текущий код с базой. Отличие HEAD само по себе допустимо только после проверки изменений в перечисленных файлах; несовпадение описанных методов — STOP. Не откатывайте чужие изменения.

## Карта тикетов

| ID  | Файл                                | Результат                                                | Приоритет | Риск   | Зависит от |
| --- | ----------------------------------- | -------------------------------------------------------- | --------- | ------ | ---------- |
| 01  | `tickets/01-remove-dwg-skip.md`     | DWG всегда экспортируется; маркер больше не используется | Critical  | low    | —          |
| 02  | `tickets/02-clean-dwg-directory.md` | Перед записью удалён прежний комплект                    | Critical  | medium | 01         |
| 03  | `tickets/03-check-source-change.md` | Изменившийся основной RVT даёт failed                    | Important | medium | 02         |

Риски тикетов — инженерная оценка ограниченного изменения. GitNexus сообщил `HIGH` для `ExportRequest.IsFreshOutputAvailable` и `TaskExecutor.Execute` из-за цепочки `ExportWorkerCommand.Prepare` → `WorkerCommandHandler.Execute` → `WorkerEventHandler.Execute`. Это не разрешение пропустить проверки других форматов.

## Решение и ограничения

Выбран повторный экспорт: меньше кода и нет ложного пропуска по датам. Альтернатива — манифест файлов и зависимостей; Владелец предпочёл более простой вариант.

DWG и изображения остаются в постоянной папке `{Base}/02_DWG/{relative}/{RevitFileName}/`: TEMP и последующий перенос ломают абсолютные ссылки изображений. Папка принадлежит только экспорту этой модели. Перед записью прежний комплект удаляется без резервной копии. При ошибке частичные результаты удаляются best-effort, статус остаётся failed.

Один процесс на одну итоговую папку — существующее условие Worker. Параллельный экспорт туда же из ленты тоже недопустим. Пакет не добавляет блокировки и не обеспечивает атомарное чтение папки потребителями.

Проверка RVT использует размер и `LastWriteTimeUtc` до открытия и после экспорта. Она обнаруживает обычное сохранение, удаление и недоступность источника; не обнаруживает подмену с сохранением размера и времени. Она не отслеживает изменения внешних связей во время запуска. Связи загружаются по существующим правилам при каждом открытии модели. Не обещать согласованный снимок всех зависимостей.

Revit API остаётся в текущем API-контексте. Не добавлять фоновые потоки, Transaction или ExternalEvent для файловых операций. Цели: Revit 2019/2023/2024/2025/2026; новые файловые вызовы должны работать на net47/net48/net8.0-windows.

## Протокол исполнителя

- The main agent keeps in context only: README, the current ticket, progress.md. Subagents don't
  see the main context — they get self-contained prompts and return short summaries with exact
  signatures, never whole files.
- One ticket at a time, in dependency order.
- Loop per ticket: explorer confirms the spec matches the code and resolves `UNVERIFIED` items
  (drift → stop and report) → implementer makes the minimal diff following the guardrails →
  build all configurations → reviewer checks the diff against the DoD (PASS or FAIL; max 2 fix
  loops, then stop and report) → update progress.md.
- After the last ticket: run verification.md scenarios in Revit and record the result.

Каждому субагенту передавайте полный текущий тикет. Он не должен открывать другие тикеты. Только основной агент обновляет `progress.md`; остальные файлы пакета исполнитель не меняет. Реализация меняет только разрешённые исходники репозитория, не зеркало `sources/`.

## Обязательные команды после каждого тикета

Из корня репозитория, PowerShell, SDK из `global.json`:

```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj
if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
foreach ($flavor in @('Debug','Release')) {
    foreach ($target in @('R19','R23','R24','R25','R26')) {
        dotnet build -c "$flavor.$target" -warnaserror
        if ($LASTEXITCODE -ne 0) { throw "Build failed: $flavor.$target" }
    }
}
```

Отсутствие SDK, Revit reference assemblies или ручного доступа к Revit — непроверенный результат, не PASS. Не менять build-конфиги ради прохождения. Перед редактированием C# выполнить GitNexus impact по символам; UNKNOWN и обрезанный ответ требуют дополнительной проверки. Перед коммитом выполнить detect_changes; сам пакет не разрешает push или merge.

После автоматических проверок выполнить [verification.md](verification.md). Хранить фактические результаты и блокеры только в [progress.md](progress.md).

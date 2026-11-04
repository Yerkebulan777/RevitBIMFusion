# Незагруженные связи: удаление без предупреждения

Дата: 2026-11-04. Требование согласовано Владельцем и реализовано в составе адаптированного [билет 02 архитектурного пакета](../02-architecture-depth/tickets/02-link-selection-rules.md). Выполняйте его в составе этого билета, а не отдельным изменением старого `DeleteUnloadedLink`. Фактическое завершение и ручные проверки фиксирует основной агент в progress.md; эта запись сама по себе не подтверждает Revit-прогон.

## Цель и база

Удаление незагруженной связи — штатная обработка модели. Оно остаётся в журнале на уровне `Information`, но не добавляет сообщение в `ResultFile.WarningMessage`.

- Репозиторий: `Yerkebulan777/RevitBIMFusion`.
- Базовая ветка: `master`.
- Базовый коммит: `fcd6332d517791ef457828acbbc0e9fe8bc20d51`.
- Источники проверены через GitHub на этом коммите; локальный checkout недоступен автору для чтения через Git.
- База: [коммит](https://github.com/Yerkebulan777/RevitBIMFusion/commit/fcd6332d517791ef457828acbbc0e9fe8bc20d51).

Исходный тикет ниже сохранён как запись решения на указанной базе и отдельно не исполняется. Для реализации используйте актуальный архитектурный билет. При разборе истории сравните HEAD с базой. Отличающийся SHA требует проверки затронутых файлов; несовпадение сигнатур или описанной логики — STOP. Не откатывайте чужие изменения и не выполняйте полный revert коммита.

## Карта тикетов

| ID  | Тикет                                                                                               | Приоритет | Риск | Зависит от |
| --- | --------------------------------------------------------------------------------------------------- | --------- | ---- | ---------- |
| 01  | [Убрать предупреждение об удалении незагруженной связи](tickets/01-remove-unloaded-link-warning.md) | Critical  | low  | —          |

Разрешены изменения `RevitUtils/Helpers/LinkHelper.cs`, `Docs/BimPluginContract.md`, `RevitUtils/AGENTS.md`. Публичный API и XML-схемы сохраняются. Предупреждения о недействительных связях и диагностика неудачного удаления сохраняются.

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

Передавайте каждому субагенту полный текущий тикет и соответствующий ему запрос из раздела «Субагенты». Только основной агент обновляет `progress.md`; остальные файлы пакета исполнитель не меняет. Исходники меняются в checkout репозитория, а не в `sources/`.

## Анализ зависимостей и проверки

Проверенная цепочка: `WorkerBridge.Services.TaskExecutor.Execute(UIApplication, TaskFile, ExportRequest)` → `RevitUtils.Helpers.LinkHelper.ManageDocumentLinks(Document, string, ILogger?)` → `WorkerBridge.Services.ResultFileMapper.FromExport(ExportResult, string, IReadOnlyList<string>)`. Пустой список даёт `WarningMessage = null`; `ResultFileWriter` не пишет XML-элемент `warningMessage` для null.

GitNexus в предыдущем анализе использовал устаревший индекс `521a8ee534f0910fbb760c149f06c7507e1dab9a`; ответ `context` содержал несвязанные ссылки и не подтверждает полноту вызывающего кода. `UNVERIFIED`: полный список внешних вызовов и актуальная оценка влияния. Перед правкой обновите индекс своего checkout и выполните `impact` для изменяемых методов; проверьте ссылки текстовым поиском. `UNKNOWN`, обрезанный ответ или несогласованный граф — STOP до разрешения неопределённости. Перед коммитом требуется `detect_changes` для того же checkout. Сам пакет не разрешает push или merge.

Проверьте все 10 конфигураций командами из тикета. Затем выполните [verification.md](verification.md). Отсутствие SDK, Revit reference assemblies, тестовой модели или доступа к Revit записывайте как блокер, а не PASS. Тестовая модель и ручные прогоны на машине исполнителя — `UNVERIFIED` до фактической проверки.

Совместимость: Revit 2019/2023/2024/2025/2026; `net47`/`net48`/`net8.0-windows7.0`. Новые Revit API-вызовы и условная компиляция не нужны. Сохраняются текущие API-контекст, `Transaction` с именем `CheckLinks` и время жизни документа. Новых collectors, потоков и зависимостей нет.

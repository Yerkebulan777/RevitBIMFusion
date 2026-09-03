# 04 — Дельта контракта BimPluginContract + XSD

Type: task
Status: open
Blocked by: 01, 03

## Question

После решения 01 (архитектура диспатча) и 03 (fresh-skip / outputFiles) — зафиксировать точные изменения контракта:

1. `BimPluginContract.md` §Команды: добавить строку `RESAVE | supported`.
2. `ResultFile`: нужно ли новое поле или `outputFiles` достаточно для пути к `.rvt`?
3. XSD `TaskFile.schema.xsd` / `ResultFile.schema.xsd`: нужны ли структурные изменения или только `commandText` расширяется без правки схемы?
4. `options` в TaskFile зарезервирован — нужны ли опции для RESAVE (например, `compact=true/false`)?

Результат тикета: точный список строк изменений в обоих документах.

## Answer

<!-- заполнить при закрытии тикета -->

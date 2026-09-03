# 02 — Revit SaveAs API для Workshared Central + Compact

Type: research
Status: claimed
Blocked by: (none)

## Question

Какой точный API Revit нужен для пересохранения detached-документа как нового workshared central с компрессией?

Нужно установить:
1. `SaveAsOptions` — `OverwriteExistingFile = true`; нужно ли `MaximumBackups`?
2. `WorksharingSaveAsOptions` — `SaveAsCentral = true`, `Compact = true`; как получить и передать объект?
3. Путь: исходный путь из TaskFile (без суффикса), `ModelPathUtils.ConvertUserVisiblePathToModelPath`.
4. Доступность API во всех TFM: Revit 2019 (net47) / 2023 (net48) / 2025–2026 (net8-windows).
5. Нужен ли `document.Regenerate()` или `Thread.Sleep(1000)` перед SaveAs, или это излишне?

## Answer

<!-- заполнить при закрытии тикета -->

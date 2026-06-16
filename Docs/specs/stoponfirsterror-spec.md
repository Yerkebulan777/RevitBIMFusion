# StopOnFirstError — смена дефолта и фиксация решения

## Статус

**Spec-фаза.** Согласовано с PM. Реализация после утверждения spec.

## Контекст

В `ExportRequest` есть флаг `StopOnFirstError`. При `true` экспорт останавливается на первой ошибке листа. При `false` — собирает все ошибки по всем листам и возвращает одним списком.

**Аудит использования (2026-06-16):**

| Файл | Использует? | Как? |
|------|:-----------:|------|
| `ExportRequest.StopOnFirstError` (свойство) | ✅ Определён | `bool StopOnFirstError { get; }` |
| `ExportRequest.FromDocument()` | ✅ Задаёт | Дефолт `true` |
| `DwgExportProcessor.ExportCore()` | ✅ Передаёт | `request.StopOnFirstError` в `SheetExportService.ExportSheets()` |
| `SheetExportService.ExportSheets()` | ✅ Проверяет | `if (stopOnFirstError) break;` — и при ошибке, и при исключении |
| `PrinterPdfProcessor` | ❌ Не использует | Использует `_config.ContinueOnError` (инвертированная логика) |
| `NwcExportProcessor` | ❌ Не использует | NWC не работает с листами |

**Вывод:** флаг **не мёртвый** — реально используется в DWG экспорте.

## Решение

### 1. Изменить дефолт в `ExportRequest.FromDocument`

- **Было:** `stopOnFirstError = true` — останов на первой ошибке
- **Стало:** `stopOnFirstError = false` — собирать все ошибки

### 2. Затронутые вызовы

| Вызывающий код | Текущий дефолт | После изменения |
|---------------|:--------------:|:---------------:|
| `ExportSingleHandler.cs:35` — `FromDocument(doc)` | `true` | `false` |
| `BimTaskExecutor.cs:45` — `FromDocument(doc, openFolderAfterExport: false)` | `true` | `false` |

Оба используют дефолт — оба получат новое поведение (сбор всех ошибок). Это **желаемое поведение** по решению PM.

### 3. Где не менять

- **`PrinterPdfProcessor`**: использует `PrinterPdfConfig.ContinueOnError`, не трогаем.
- **`NwcExportProcessor`**: не использует листы, не трогаем.

## План изменений

| Файл | Что менять |
|------|-----------|
| `ExportModule/Core/ExportRequest.cs` | Строка 36: `stopOnFirstError = true` → `false` |
| `ExportModule/ALGORITHM.md` | Строка 67: обновить `default true` → `default false` |
| `CONTRIBUTING.md` | Примеры мёртвого кода с `StopOnFirstError` — обновить (флаг больше не мёртвый, но дефолт изменён) |
| `ROADMAP.md` | Отметить M2/M7 пункт как выполненный, убрать из TODO |
| `CHANGELOG.md` | Добавить запись в `[Unreleased]` |

### НЕ менять

- `SheetExportService.cs` — логика корректна, использует параметр как есть
- `DwgExportProcessor.cs` — передаёт флаг как есть, менять не нужно
- `PrinterPdfProcessor.cs` — не использует `StopOnFirstError`
- `CONTRIBUTING.md` чек-лист — пример мёртвого кода остаётся как образовательный, но с уточнением

## Риски

| Риск | Вероятность | Митигация |
|------|:-----------:|-----------|
| Пользователь ожидает останов на первой ошибке | Низкая | В UI нет выбора `StopOnFirstError`, это внутренний флаг. Никто не жалуется. |
| Telegram Bot получит больше ошибок в одном сообщении | Низкая | Это и есть цель — пользователь видит все упавшие листы за раз. |

## Done criteria

- [ ] `ExportRequest.FromDocument` дефолт `stopOnFirstError = false`
- [ ] Документация обновлена (ALGORITHM.md, ROADMAP.md, CHANGELOG.md)
- [ ] Сборка на 3 платформах — 0 errors
- [ ] Git commit

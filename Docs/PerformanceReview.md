# Обзор производительности

Аудит 2026-07-17…2026-07-23. Все 8 пунктов закрыты; детали — в git history (`PerformanceReview` до сокращения).

| # | Файл | Проблема | Статус |
|---|------|----------|--------|
| 1 | `SheetBrowserComparer` | API на каждый `Compare` | ✅ decorate-sort-undecorate |
| 2 | `AppLogger` | open/close на каждую строку | ✅ `StreamWriter` + `AutoFlush` |
| 3 | `TitleBlockHelper` | дубли коллекторов/транзакций | ✅ `TryPrepareSheetLayout` (без crop) |
| 4 | `ElementDataExporter` | `GetElement(typeId)` на элемент | ✅ кэш typeId→name |
| 5 | `TitleBlockHelper` | `HideElements` по одному | ✅ пакетный вызов |
| 6 | `NwcViewService` | LINQ вместо native filter | ⏭ сознательно |
| 7 | `RevitProcessWatchdog` | межпоточность | ✅ → класс удалён, crash-handlers в `Application` |
| 8 | `PdfFilesMerger` | `PdfReader` до проверки файла | ✅ guard перед конструктором |

**Открытые кандидаты** (не входили в аудит): нарастающий backoff в `FileValidator.VerifyFileWithRetry`; см. [`Docs/TODO.md`](TODO.md).

**Паттерны, не трогать:** `GetElementCount()` в `CanExport`; фильтры до LINQ; один `Regenerate` на лист в print pipeline; `VirtualPrinterQueue` через `WaitAny`.

# CommonUtils

Без Revit API: логи, файлы, диагностика.

- `HandlerRegistry` — `SetResolver` / `Resolve<T>`.
- Пути: `DirectoryLocator` (секции PDF/DWG/NWC/IFC/DATA + `{relative}`), `PathNormalizer.SanitizeForLog`.
- Файлы: `FileCleaner` — best-effort, команду не валит; `FileValidator.VerifyFileWithRetry`; `OutputFreshness`.
- `BatchSplitter.Apply` — делит сбойную пачку пополам до отдельных элементов (очистка RESAVE).
- `MarkdownTable` — экранирует `\|` (экспорт DATA, отчёт `DimensionBatch`). `ErrorFormatter` — `{path}: {category} — {reason}`.
- Логи: `LogManager`, `AppLogger`, `LoggerFactory`; путь — [корень](../AGENTS.md#logs). `LogManager.MinimumLevel` по умолчанию `Information` (INF/WRN/ERR/FTL); `Debug` включает DBG. `Shutdown` сохраняет лог и сбрасывает порог.

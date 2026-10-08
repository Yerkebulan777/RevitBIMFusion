# CommonUtils

Revit-free: логи, файлы, диагностика.

- `HandlerRegistry` — `SetResolver` / `Resolve<T>`.
- Пути: `DirectoryLocator` (секции PDF/DWG/NWC/IFC/DATA + `{relative}`), `PathNormalizer.SanitizeForLog`.
- Файлы: `FileCleaner` — best-effort, команду не валит; `FileValidator.VerifyFileWithRetry`; `OutputFreshness`.
- Markdown: `MarkdownDocument` — преамбула и секции `## `, замена секции по заголовку, атомарная запись (анализ AutoDIM); `MarkdownTable` — строки с экранированием `\|` (экспорт DATA и анализ AutoDIM).
- Ошибки: `ErrorFormatter` — `{path}: {category} — {reason}`.
- Логи: `LogManager`, `AppLogger`, `LoggerFactory`; путь лога — [корень](../AGENTS.md#projects). `LogManager.MinimumLevel` — порог записи (по умолчанию `Information`: INF/WRN/ERR/FTL; опустить до `Debug`, чтобы писать DBG). `Shutdown` / `ShutdownAndDiscardIfClean` сбрасывают порог. Worker: `ShutdownAndDiscardIfClean` — лог удаляется без ERR/FTL.

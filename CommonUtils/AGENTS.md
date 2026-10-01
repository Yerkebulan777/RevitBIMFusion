# CommonUtils

Revit-free: логи, файлы, диагностика.

| Зона | Классы |
|------|--------|
| Commands | `HandlerRegistry` — `SetResolver` / `Resolve<T>` |
| Paths | `DirectoryLocator` (секции PDF/DWG/NWC/IFC/DATA + `{relative}`), `PathValidator`, `PathNormalizer.SanitizeForLog` |
| Files | `FileCleaner` (best-effort, команду не валит), `FileValidator.VerifyFileWithRetry`, `OutputFreshness` |
| Markdown | `MarkdownDocument` — преамбула и секции `## `, замена секции по заголовку, атомарная запись; `MarkdownTable` — строки таблицы с экранированием `\|`. Таблицы — экспорт DATA и анализ AutoDIM, документ — анализ AutoDIM |
| Errors | `ErrorFormatter` (`{path}: {category} — {reason}`), `StringHelper.BuildSheetExportName` |
| Logging | `LogManager`, `AppLogger`, `LoggerFactory`; путь лога — [корень](../AGENTS.md#projects). Worker: `ShutdownAndDiscardIfClean` без ERR/FTL |

# CommonUtils

Revit-free: логи, файлы, диагностика.

| Зона | Классы |
|------|--------|
| Commands | `HandlerRegistry` — `SetResolver` / `Resolve<T>` |
| Paths | `DirectoryLocator` (секции PDF/DWG/NWC/IFC/DATA + `{relative}`), `PathValidator`, `PathNormalizer.SanitizeForLog` |
| Files | `FileCleaner` (best-effort, команду не валит), `FileValidator.VerifyFileWithRetry`, `OutputFreshness`, `FileHelper` |
| Errors | `ErrorCollector`, `ErrorFormatter` (`{path}: {category} — {reason}`), `StringHelper.BuildSheetExportName` |
| Logging | `LogManager`, `AppLogger`, `LoggerFactory`; путь лога — [корень](../AGENTS.md#projects). Worker: `ShutdownAndDiscardIfClean` без ERR/FTL |

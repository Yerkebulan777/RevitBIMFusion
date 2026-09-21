# CommonUtils

Revit-free: логи, файлы, диагностика. `HandlerRegistry` без Revit. Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md).

| Зона | Классы |
|------|--------|
| Commands | `HandlerRegistry` — `SetResolver` / `Resolve<T>` |
| Paths | `DirectoryLocator` (секции PDF/DWG/NWC/IFC/DATA + `{relative}`), `PathValidator`, `PathNormalizer.SanitizeForLog` |
| Files | `FileCleaner` (best-effort, не валит команду), `FileValidator.VerifyFileWithRetry`, `OutputFreshness`, `FileHelper` |
| Errors | `ErrorCollector`, `ErrorFormatter` (`{path}: {category} — {reason}`), `StringHelper.BuildSheetExportName` |
| Logging | `LogManager` → `Logs/{CommandText}/{RevitFileName} {CommandText}.log`; Worker: `ShutdownAndDiscardIfClean`, если не было ERR/FTL. `AppLogger`, `LoggerFactory`. Startup: `RevitBIMFusion.log` |

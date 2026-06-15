# Changelog

Все заметные изменения фиксируются в этом файле.
Формат основан на [Keep a Changelog](https://keepachangelog.com/ru/1.0.0/).

---

## [Unreleased]

### Added
- `IBimTaskExecutor` интерфейс и `BimTaskExecutor` (host-имплементация, `RevitBIMFusion/Infrastructure/Worker/`) — маппинг команд `PDF`/`DWG`/`NWC` на `ExportCoordinator`
- `[CopyResultToClipboard]` на `ExportModuleDispatchedCommand` — результат экспорта теперь автокопируется в clipboard, как у `WorkerDispatchedCommand`

### Removed
- Тестовый проект `WorkerBridge.Tests` (xUnit) вместе с пакетами `Microsoft.NET.Test.Sdk`, `xunit`, `xunit.runner.visualstudio` и записями в `RevitBIMFusion.sln`. Тесты больше не входят в workflow проекта.

### Changed
- **Политика проекта: unit-тесты не используются.** Тестовые проекты (xUnit/NUnit и пр.) не создаются и в ROADMAP не планируются. Верификация — ручная: запуск в реальном Revit, инспекция артефактов экспорта, code review, сборка на ключевых конфигурациях.

---

## [0.3.0] — 2026-06

### Added
- **WorkerBridge** — полная реализация контракта `TaskFile` / `ResultFile` с атомарной записью
- Поддержка `task.options: JsonElement?` (extensible JSON, кроссплатформенно)
- Автоматическое определение task-файла из `Environment.GetCommandLineArgs()`
- Fallback на `OpenFileDialog` для ручной отладки без Worker
- `MockBimTaskExecutor` — dev-mock с рандомной задержкой 30–300 с и 20% сбоев
- `[CopyResultToClipboard]` атрибут для автокопирования результата команды

### Changed
- `CommandContext` — иммутабельный снапшот (убран статический `Context.UiApplication`)
- `[CommandBehavior]` заменяет пару `[Transaction]` + `[Regeneration]`
- `ResultFileWriter.Write` использует путь из `task.resultFilePath` (раньше вычислял сам)
- `WorkerBridge` добавлен в `.sln` и `RevitBIMFusion.csproj` как `ProjectReference`

### Fixed
- `TaskFile.Options` был `string?`, теперь `JsonElement?` (корректная десериализация сложных JSON-объектов)
- Атомарная запись: `result.tmp` → `File.Move` с `overwrite` на net5+, `Delete+Move` на net48

---

## [0.2.0] — 2025

### Added
- **ExportModule** — экспорт PDF / DWG / NWC через `ExportCoordinator` + `IExportProcessor`
- `DwgExportProcessor`, `NwcExportProcessor`, `PdfExportProcessor`
- 10 контроллеров доступности команд (`Availability/`)
- Поддержка Revit 2025 и 2026 (.NET 8.0-windows)

### Changed
- Переход на Centralized Package Management (`Directory.Packages.props`)
- `PolySharp` добавлен для полифиллов на .NET Framework 4.x

---

## [0.1.0] — 2024

### Added
- Начальная архитектура: `DispatchedRevitCommand<THandler>`, `ICommandHandler`, `CommandContext`
- Dependency Injection через `Microsoft.Extensions.Hosting`
- Structured logging через Serilog (файл + Debug sink)
- `ServiceCollectionBuilder` — точка сборки DI-контейнера
- `RibbonPanelBuilder` — лента Revit
- **CommonUtils**: `ArgumentGuard`, `PathHelper`, `ServiceProviderHost`, `ProcessTasks`
- **RevitUtils**: 30+ helpers (параметры, геометрия, листы, семейства, уровни и др.)
- Поддержка Revit 2019, 2023, 2024 (.NET Framework 4.7/4.8)

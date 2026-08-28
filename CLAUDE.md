# CLAUDE.md

Guidance for AI agents working in this repository.

## Project Overview

RevitBIMFusion — Revit add-in (2019–2026): BIM automation, export, WorkerBridge. Explicit composition in `AppServices`, handler-based commands, structured logging.

## Cross-Platform Compatibility

**All code MUST build on all target platforms.**

| Revit | TFM |
|-------|-----|
| 2019 | net47 |
| 2023–2024 | net48 |
| 2025–2026 | net8.0-windows |

- `#if NET5_0_OR_GREATER` — только для различий framework API, не для синтаксиса C#
- Локальная и pre-commit проверка — `Debug.R23`. CI (`build.yml`) собирает решение и гоняет тесты на `Debug.R25` (`-warnaserror`); Qodana анализирует `Debug.R26`. Полная матрица R19/R23/R26 — вручную перед релизами и изменениями кросс-версионного кода.

### PolySharp — Single C# Syntax for All TFM

PolySharp 1.16.0 polyfills на net4x. Современный синтаксис (`arr[^1]`, `s[a..]`, records, `init`) — везде.

**CS0518/CS0656:** не переписывай синтаксис — проверь `PolySharpExcludeGeneratedTypes` в `Directory.Build.targets` (не должны быть `System.Index`/`System.Range`).

## Build

```powershell
dotnet build -c "Debug.R19"   # net47
dotnet build -c "Debug.R23"   # net48
dotnet build -c "Debug.R26"   # net8.0-windows
```

Конфигурации: `Debug.R19`…`Release.R26` → Revit 2019–2026, символы `REVIT2019`…`REVIT2026`. F5 в VS запускает Revit, add-in деплоится в AddIns.

**Рабочая версия — Revit 2023 (`Debug.R23`, net48).** Ручная проверка изменений и отладка ведутся в 2023; прочие версии (2019/2025/2026) — по необходимости. Деплой в AddIns управляется только главным проектом (`RevitBIMFusion.csproj`, `<DeployAddin>true</DeployAddin>`) — он собирает весь bundle и копирует его в `%APPDATA%\Autodesk\Revit\Addins\<версия>\`. Сборка отдельного модуля (напр. `AutoDimensionModule`) кладёт DLL только в `bin\` и **не деплоит** в AddIns. Поэтому для проверки в Revit собирай главный проект:

```powershell
dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c "Debug.R23"   # деплой в Addins\2023\
```

Если Revit открыт во время деплоя — перезапустите его, иначе старая DLL остаётся в памяти.

## Tests

Единственный тест-проект — `AutoDimensionModule.Tests` (xunit). Тесты всегда **один TFM — `net8.0`**: без мульти-таргета, без конфигураций по Revit-версиям и без `#if REVIT20xx`. Тестируется только чистая логика без Revit API — исходники модулей линкуются `<Compile Include>`; новый тест добавляется в этот же проект, отдельные NET-версии для тестов не заводятся. Запуск: локально `dotnet test AutoDimensionModule.Tests`, в CI — одна конфигурация `Debug.R25` (build.yml).

## Architecture

1. **Composition root:** `AppServices.Initialize()` — сервисы, процессоры, `HandlerRegistry`.
2. **Commands:** `RevitApplicationCommand<THandler>` + `IApplicationCommandHandler` — единственный паттерн. Детали: [`Docs/Architecture.md`](Docs/Architecture.md).
3. **Composition:** без DI-контейнера; handler — per execution, сервисы — reused.
4. **MVVM:** не используется.

### Logging

- Каталог: `~/Documents/RevitBIMFusion/`
- Старт: `RevitBIMFusion.log`
- Задача: `Logs/{CommandText}/{RevitFileName} {CommandText}.log`
- Backend: `CommonUtils.Logging` (`AppLogger`), structured `ILogger<T>`

## Projects

**Read module `AGENTS.md` before editing a module.**

| Project | Role | Guide |
|---------|------|-------|
| `RevitBIMFusion` | Host: entry, ribbon, `AppServices` | [AGENTS.md](RevitBIMFusion/AGENTS.md) — startup, ribbon |
| `CommonUtils` | Logging, filesystem, Revit-free утилиты | [AGENTS.md](CommonUtils/AGENTS.md) |
| `GeometryUtils` | Чистая 2D-математика/топология (без Revit API) | [AGENTS.md](GeometryUtils/AGENTS.md) — planar graph, contour |
| `RevitUtils` | Revit API helpers | [AGENTS.md](RevitUtils/AGENTS.md) — helpers, constraints |
| `DrawingExportModule` | PDF/DWG/NWC/IFC/DATA | [AGENTS.md](DrawingExportModule/AGENTS.md) — processors · [алгоритм/пути](Docs/Export.md) |
| `WorkerBridge` | TaskFile/ResultFile XML | [AGENTS.md](WorkerBridge/AGENTS.md) — contract flow |
| `AutoDimensionModule` | Auto-dimension (ribbon only) | [AGENTS.md](AutoDimensionModule/AGENTS.md) — алгоритм |
| `ProjectParametersExportModule` | Экспорт общих параметров в ФOP (ribbon only) | [Architecture](Docs/Architecture.md#projectparametersexportmodule) |
| `VerticalReinforcementModule` | Wall reinforcement (ribbon only) | [AGENTS.md](VerticalReinforcementModule/AGENTS.md) |
| `AutoDimensionModule.Tests` | xunit-тесты чистой логики (только net8.0) | [Tests](#tests) |

## Development

- Style: **MUST follow** [`STYLEGUIDE.md`](STYLEGUIDE.md)
- **Update docs in the same commit** when changing public API, contract, or architecture. Stale docs = bug
- Build config: `Directory.Build.props`, `Directory.Packages.props`, `Directory.Build.targets`, `RevitBIMFusion.addin`
- [`Docs/Architecture.md`](Docs/Architecture.md) — structure, commands, modules
- [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md) — TaskFile/ResultFile XML
- [`Docs/Export.md`](Docs/Export.md) — export algorithm (contract: paths, sheet naming, invariants)
- GitNexus code intelligence: [`AGENTS.md`](AGENTS.md)

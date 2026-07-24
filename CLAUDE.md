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
- Pre-commit: `Debug.R19`, `Debug.R23`, `Debug.R26`

### PolySharp — Single C# Syntax for All TFM

PolySharp 1.15.0 polyfills на net4x. Современный синтаксис (`arr[^1]`, `s[a..]`, records, `init`) — везде.

**CS0518/CS0656:** не переписывай синтаксис — проверь `PolySharpExcludeGeneratedTypes` в `Directory.Build.targets` (не должны быть `System.Index`/`System.Range`).

## Build

```powershell
dotnet build -c "Debug.R19"   # net47
dotnet build -c "Debug.R23"   # net48
dotnet build -c "Debug.R26"   # net8.0-windows
```

Конфигурации: `Debug.R19`…`Release.R26` → Revit 2019–2026, символы `REVIT2019`…`REVIT2026`. F5 в VS запускает Revit, add-in деплоится в AddIns.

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

| Project | Role |
|---------|------|
| `RevitBIMFusion` | Host: entry, ribbon, `AppServices` |
| `CommonUtils` | Logging, filesystem |
| `RevitUtils` | Revit API helpers |
| `ExportModule` | PDF/DWG/NWC/IFC/DATA |
| `WorkerBridge` | TaskFile/ResultFile XML |
| `DimensionModule` | Auto-dimension (ribbon only) |

## Key Files

`Directory.Build.props`, `Directory.Packages.props`, `Directory.Build.targets`, `RevitBIMFusion.addin`, `.editorconfig`

## Development

- Style: [`CODESTYLEGUIDE.md`](CODESTYLEGUIDE.md)
- **Read module `AGENTS.md` before editing a module**
- **Update docs in the same commit** when changing public API, contract, or architecture
- Stale docs = bug

## Module AGENTS.md

| Module | File | Focus |
|--------|------|-------|
| Host | [`RevitBIMFusion/AGENTS.md`](RevitBIMFusion/AGENTS.md) | Startup, ribbon, `TaskExecutor` |
| Export | [`ExportModule/AGENTS.md`](ExportModule/AGENTS.md) | Processors, PDF invariants |
| Worker | [`WorkerBridge/AGENTS.md`](WorkerBridge/AGENTS.md) | Contract flow, critical rules |
| CommonUtils | [`CommonUtils/AGENTS.md`](CommonUtils/AGENTS.md) | Logging, filesystem |
| RevitUtils | [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md) | Helpers, constraints |
| Dimension | [`DimensionModule/AGENTS.md`](DimensionModule/AGENTS.md) | Auto-dimension algorithm |

## Docs

- [`Docs/Architecture.md`](Docs/Architecture.md) — structure, commands, modules
- [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md) — TaskFile/ResultFile XML

> GitNexus: [`AGENTS.md` → GitNexus](AGENTS.md).

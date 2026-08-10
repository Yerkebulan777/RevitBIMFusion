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
- Automatic and pre-commit verification: `Debug.R23` only. Qodana analyzes `Debug.R26`; run `/build-all-revit` manually for the full R19/R23/R26 matrix.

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
| `CommonUtils` | Logging, filesystem, простые Revit-free утилиты |
| `GeometryUtils` | Чистая 2D-математика/топология (без Revit API) |
| `RevitUtils` | Revit API helpers |
| `ExportModule` | PDF/DWG/NWC/IFC/DATA |
| `WorkerBridge` | TaskFile/ResultFile XML |
| `AutoDimensionModule` | Auto-dimension (ribbon only) |

## Key Files

`Directory.Build.props`, `Directory.Packages.props`, `Directory.Build.targets`, `RevitBIMFusion.addin`, `.editorconfig`, `STYLEGUIDE.md`

## Development

- Style: **MUST follow** [`STYLEGUIDE.md`](STYLEGUIDE.md)
- **Read module `AGENTS.md` before editing a module**
- **Update docs in the same commit** when changing public API, contract, or architecture
- Stale docs = bug

## Module AGENTS.md

| Module | File | Focus |
|--------|------|-------|
| Host | [`RevitBIMFusion/AGENTS.md`](RevitBIMFusion/AGENTS.md) | Startup, ribbon |
| Export | [`ExportModule/AGENTS.md`](ExportModule/AGENTS.md) | Processors, PDF invariants |
| Worker | [`WorkerBridge/AGENTS.md`](WorkerBridge/AGENTS.md) | Contract flow, critical rules |
| CommonUtils | [`CommonUtils/AGENTS.md`](CommonUtils/AGENTS.md) | Logging, filesystem |
| GeometryUtils | [`GeometryUtils/AGENTS.md`](GeometryUtils/AGENTS.md) | 2D-топология, planar graph, contour |
| RevitUtils | [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md) | Helpers, constraints |
| Dimension | [`AutoDimensionModule/AGENTS.md`](AutoDimensionModule/AGENTS.md) | Auto-dimension algorithm |

## Docs

- [`Docs/Architecture.md`](Docs/Architecture.md) — structure, commands, modules
- [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md) — TaskFile/ResultFile XML

> GitNexus: [`AGENTS.md` → GitNexus](AGENTS.md).

<!-- gitnexus:start -->
# GitNexus — Code Intelligence

This project is indexed by GitNexus as **RevitBIMFusion** (1898 symbols, 4287 relationships, 156 execution flows). Use the GitNexus MCP tools to understand code, assess impact, and navigate safely.

> Index stale? Run `node .gitnexus/run.cjs analyze` from the project root — it auto-selects an available runner. No `.gitnexus/run.cjs` yet? `npx gitnexus analyze` (npm 11 crash → `npm i -g gitnexus`; #1939).

## Always Do

- **MUST run impact analysis before editing any symbol.** Before modifying a function, class, or method, run `impact({target: "symbolName", direction: "upstream"})` and report the blast radius (direct callers, affected processes, risk level) to the user.
- **MUST run `detect_changes()` before committing** to verify your changes only affect expected symbols and execution flows. For regression review, compare against the default branch: `detect_changes({scope: "compare", base_ref: "master"})`.
- **MUST warn the user** if impact analysis returns HIGH or CRITICAL risk before proceeding with edits.
- When exploring unfamiliar code, use `query({search_query: "concept"})` to find execution flows instead of grepping. It returns process-grouped results ranked by relevance.
- When you need full context on a specific symbol — callers, callees, which execution flows it participates in — use `context({name: "symbolName"})`.
- For security review, `explain({target: "fileOrSymbol"})` lists taint findings (source→sink flows; needs `analyze --pdg`).

## Never Do

- NEVER edit a function, class, or method without first running `impact` on it.
- NEVER ignore HIGH or CRITICAL risk warnings from impact analysis.
- NEVER rename symbols with find-and-replace — use `rename` which understands the call graph.
- NEVER commit changes without running `detect_changes()` to check affected scope.

## Resources

| Resource | Use for |
|----------|---------|
| `gitnexus://repo/RevitBIMFusion/context` | Codebase overview, check index freshness |
| `gitnexus://repo/RevitBIMFusion/clusters` | All functional areas |
| `gitnexus://repo/RevitBIMFusion/processes` | All execution flows |
| `gitnexus://repo/RevitBIMFusion/process/{name}` | Step-by-step execution trace |

## CLI

| Task | Read this skill file |
|------|---------------------|
| Understand architecture / "How does X work?" | `.claude/skills/gitnexus/gitnexus-exploring/SKILL.md` |
| Blast radius / "What breaks if I change X?" | `.claude/skills/gitnexus/gitnexus-impact-analysis/SKILL.md` |
| Trace bugs / "Why is X failing?" | `.claude/skills/gitnexus/gitnexus-debugging/SKILL.md` |
| Rename / extract / split / refactor | `.claude/skills/gitnexus/gitnexus-refactoring/SKILL.md` |
| Tools, resources, schema reference | `.claude/skills/gitnexus/gitnexus-guide/SKILL.md` |
| Index, status, clean, wiki CLI commands | `.claude/skills/gitnexus/gitnexus-cli/SKILL.md` |

<!-- gitnexus:end -->

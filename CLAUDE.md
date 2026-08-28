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

<!-- gitnexus:start -->
# GitNexus — Code Intelligence

This project is indexed by GitNexus as **RevitBIMFusion** (2725 symbols, 7123 relationships, 224 execution flows).

> Index stale? Run `node .gitnexus/run.cjs analyze --index-only` from the project root — it auto-selects an available runner. No `.gitnexus/run.cjs` yet? Bootstrap with `npx`, `bunx`, or `pnpm dlx` — e.g. `bunx gitnexus@latest analyze` (npm 11 npx crash; #1939).

## Always Do

- **MUST run impact analysis before editing.** Use `impact({target: "symbolName", direction: "upstream"})` (MCP) or `node .gitnexus/run.cjs impact "symbolName" --direction upstream --repo .` (CLI fallback); report callers, processes, and risk. Never substitute grep for graph analysis.
- **MUST analyze graph changes before committing.** Use `detect_changes({scope: "all"})` (MCP) or `node .gitnexus/run.cjs detect-changes --scope all --repo .` (CLI fallback). `partial: true` or `truncated: true` is not a clean check — a zero means unseen, not unaffected; re-run it. For regression review: `detect_changes({scope: "compare", base_ref: "main"})` or `node .gitnexus/run.cjs detect-changes --scope compare --base-ref "main" --repo .`.
- **MUST warn the user** if impact analysis returns HIGH or CRITICAL risk before proceeding with edits.
- **MUST treat `risk: UNKNOWN` as unresolved, not as low.** An empty caller set is not evidence the symbol is unused — it can also mean the callers are not resolvable by the index (plain-object property access, dynamic dispatch, cross-language calls). `impact` pairs `UNKNOWN` with a `riskNote` saying so. Confirm with a text search before treating the symbol as safe to change or delete; do not proceed on the strength of a zero.
- When exploring unfamiliar code, use `query({search_query: "concept"})` to find execution flows instead of grepping. It returns process-grouped results ranked by relevance.
- When you need full context on a specific symbol — callers, callees, which execution flows it participates in — use `context({name: "symbolName"})`.
- For security review, `explain({target: "fileOrSymbol"})` lists taint findings (source→sink flows; needs `analyze --pdg`).

## Never Do

- NEVER edit a function, class, or method before MCP/CLI impact analysis.
- NEVER ignore HIGH or CRITICAL risk warnings from impact analysis, and never read `UNKNOWN` as an all-clear — it means the walk could not answer, which is the one verdict that requires confirming by other means.
- NEVER rename symbols with find-and-replace — use `rename` which understands the call graph.
- NEVER commit before MCP/CLI graph change analysis.

## Resources

| Resource | Use for |
| --- | --- |
| `gitnexus://repo/RevitBIMFusion/context` | Codebase overview, check index freshness |
| `gitnexus://repo/RevitBIMFusion/clusters` | All functional areas |
| `gitnexus://repo/RevitBIMFusion/processes` | All execution flows |
| `gitnexus://repo/RevitBIMFusion/process/{name}` | Step-by-step execution trace |

## CLI

| Task | Read this skill file |
| --- | --- |
| Understand architecture / "How does X work?" | `.claude/skills/gitnexus-exploring/SKILL.md` |
| Blast radius / "What breaks if I change X?" | `.claude/skills/gitnexus-impact-analysis/SKILL.md` |
| Trace bugs / "Why is X failing?" | `.claude/skills/gitnexus-debugging/SKILL.md` |
| Rename / extract / split / refactor | `.claude/skills/gitnexus-refactoring/SKILL.md` |
| Tools, resources, schema reference | `.claude/skills/gitnexus-guide/SKILL.md` |
| Index, status, clean, wiki CLI commands | `.claude/skills/gitnexus-cli/SKILL.md` |

<!-- gitnexus:end -->

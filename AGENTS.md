# AGENTS.md

This file provides guidance to WARP (warp.dev) when working with code in this repository.

## Project Overview

RevitBIMFusion is a multi-version Autodesk Revit add-in for BIM automation. It supports Revit 2019-2026 across different .NET frameworks using a modular architecture with dependency injection.

> **Архитектура, модульная система, паттерн команд, DI, логгирование** — в [`Docs/Architecture.md`](Docs/Architecture.md).  
> **Полный индекс файлов по модулям** — в [`Docs/Modules.md`](Docs/Modules.md).

## Build Commands

```powershell
# Build specific Revit version (use dot form for dotnet build)
dotnet build -c "Debug.R25"
dotnet build -c "Release.R26"

# Build with MSBuild (alternative — space form)
msbuild RevitBIMFusion.sln /p:Configuration="Debug R25" /p:Platform="Any CPU"

# Clean
dotnet clean
```

Build configurations: `Debug.R19`, `Debug.R23`, `Debug.R24`, `Debug.R25`, `Debug.R26`, `Release.R19`, `Release.R23`, `Release.R24`, `Release.R25`, `Release.R26`

> `Debug.R25` (dot form) for `dotnet build`; `Debug R25` (space form) for VS Configuration Manager / MSBuild.

### ⚠️ Обязательная проверка всех платформ

**Перед каждым коммитом/PR проверять сборку на 3 ключевых конфигурациях:**
```powershell
dotnet build -c "Debug.R19"   # .NET Framework 4.7 (Revit 2019)
dotnet build -c "Debug.R23"   # .NET Framework 4.8 (Revit 2023)
dotnet build -c "Debug.R26"   # .NET 8.0-windows (Revit 2026)
```
Это покрывает все 3 целевые платформы. Пропуск любой из них — блокер для PR.

## Target Framework Mapping

| Revit Version | Framework | Compiler Directive |
|---------------|-----------|-------------------|
| 2019 | net47 | `REVIT2019` |
| 2023, 2024 | net48 | `REVIT2023`, `REVIT2024` |
| 2025, 2026 | net8.0-windows | `REVIT2025`, `REVIT2026` |

### **⚠️ CRITICAL: Universal Code Requirement**

**ALL code MUST work on BOTH .NET Framework 4.8 AND .NET 8.0-windows**

**Rules for writing universal code:**
1. ✅ Write framework-agnostic code whenever possible (no conditional compilation needed)
2. ✅ Use `#if NET5_0_OR_GREATER` or `#if !NET5_0_OR_GREATER` only when framework APIs differ
3. ✅ Always test on **all three** key configurations: `Debug.R19` (net47), `Debug.R23` (net48), `Debug.R26` (net8.0-windows)
4. ❌ Never use .NET 8.0-only APIs without conditional compilation guards
5. ❌ Never assume only one framework will be used

**Example of conditional compilation when needed:**
```csharp
#if REVIT2023 || REVIT2024
    // .NET Framework 4.8 specific code
#elif REVIT2025 || REVIT2026
    // .NET 8.0 specific code
#endif

// For framework-level differences (preferred):
#if NET5_0_OR_GREATER
    var version = Environment.OSVersion.Version;  // Works reliably on .NET 5+
#else
    var version = GetVersionFromRegistry();  // Fallback for .NET Framework 4.8
#endif
```

## Architecture Quick Reference

> Полное описание — [`Docs/Architecture.md`](Docs/Architecture.md).

- **Module System:** `XxxModule.RegisterServices(IServiceCollection)` → явно в `ServiceCollectionBuilder.Build()`.
- **Command Pattern:** `DispatchedRevitCommand<THandler>` (обёртка Revit API) → `ICommandHandler.Execute(CommandContext, out string)` (бизнес-логика).
- **Dependency Injection:** `ServiceProviderHost.GetRequiredService<T>()` или constructor injection.
- **Logging:** `ILogger<T>` via DI → `~/Documents/RevitBIMFusion/RevitBIMFusion.log` (Serilog).

### Key Projects

| Проект | Категория | Назначение | Документация |
|--------|-----------|-----------|-------------|
| `RevitBIMFusion/` | Host | Точка входа, DI, ribbon, dispatched commands | [`AGENTS.md`](RevitBIMFusion/AGENTS.md) |
| `ExportModule/` | Feature | Экспорт PDF/DWG/NWC | [`AGENTS.md`](ExportModule/AGENTS.md) · [`ALGORITHM.md`](ExportModule/ALGORITHM.md) |
| `WorkerBridge/` | Bridge | Мост к BIM Worker (TaskFile/ResultFile JSON) | [`AGENTS.md`](WorkerBridge/AGENTS.md) · [`ALGORITHM.md`](WorkerBridge/ALGORITHM.md) |
| `CommonUtils/` | Infrastructure | Инфраструктура команд, хостинг | [`AGENTS.md`](CommonUtils/AGENTS.md) |
| `RevitUtils/` | Infrastructure | Хелперы Revit API | [`AGENTS.md`](RevitUtils/AGENTS.md) |

## Critical Gotchas

- **Nullable Reference Types**: Enabled globally — do NOT add `#nullable enable` to individual files
- **ILRepack**: Excludes Revit assemblies (`RevitAPI*.dll`, `UIFramework.dll`, `AdWindows.dll`)
- **Revit Context**: External commands run on UI thread — no `async/await` in `Execute` methods
- **Transactions**: Always wrap Revit document modifications in `Transaction` blocks
- **Build configurations**: Use the **dot** form — `Debug.R25`, `Release.R26` — when running `dotnet build` (the space form `Debug R25` is the VS Configuration Manager display name)

## Module AGENTS.md

| Module | File | Содержимое |
|--------|------|-----------|
| RevitBIMFusion (host) | [`RevitBIMFusion/AGENTS.md`](RevitBIMFusion/AGENTS.md) | DI setup, ribbon, dispatched commands, availability controllers |
| ExportModule | [`ExportModule/AGENTS.md`](ExportModule/AGENTS.md) | Export flow, IExportProcessor, adding new formats |
| WorkerBridge | [`WorkerBridge/AGENTS.md`](WorkerBridge/AGENTS.md) | TaskFile/ResultFile contract, atomic write, BimTaskExecutor |
| CommonUtils | [`CommonUtils/AGENTS.md`](CommonUtils/AGENTS.md) | ICommandHandler, CommandContext, ServiceProviderHost, utilities |
| RevitUtils | [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md) | Revit API helpers by category (geometry, params, views, etc.) |

## Documentation

- [`Docs/Architecture.md`](Docs/Architecture.md) — solution structure, startup flow, command pattern, module system
- [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md) — TaskFile/ResultFile JSON contract for WorkerBridge
- [`Docs/Performance.md`](Docs/Performance.md) — performance patterns for Revit element processing
- [`Docs/Modules.md`](Docs/Modules.md) — full module index with file tables
- [`CONTRIBUTING.md`](CONTRIBUTING.md) — coding standards (DRY/KISS/YAGNI), layers, Nice3point reference
- [`ROADMAP.md`](ROADMAP.md) — development roadmap with priorities M0–M7
- [`Docs/Recommendations.md`](Docs/Recommendations.md) — strategic recommendations, risk assessment, best practices audit

<!-- gitnexus:start -->
# GitNexus — Code Intelligence

This project is indexed by GitNexus as **RevitBIMFusion** (1048 symbols, 1831 relationships, 77 execution flows). Use the GitNexus MCP tools to understand code, assess impact, and navigate safely.

> Index stale? Run `node .gitnexus/run.cjs analyze` from the project root — it auto-selects an available runner. No `.gitnexus/run.cjs` yet? `npx gitnexus analyze` (npm 11 crash → `npm i -g gitnexus`; #1939).

## Always Do

- **MUST run impact analysis before editing any symbol.** Before modifying a function, class, or method, run `impact({target: "symbolName", direction: "upstream"})` and report the blast radius (direct callers, affected processes, risk level) to the user.
- **MUST run `detect_changes()` before committing** to verify your changes only affect expected symbols and execution flows. For regression review, compare against the default branch: `detect_changes({scope: "compare", base_ref: "master"})`.
- **MUST warn the user** if impact analysis returns HIGH or CRITICAL risk before proceeding with edits.
- When exploring unfamiliar code, use `query({query: "concept"})` to find execution flows instead of grepping. It returns process-grouped results ranked by relevance.
- When you need full context on a specific symbol — callers, callees, which execution flows it participates in — use `context({name: "symbolName"})`.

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

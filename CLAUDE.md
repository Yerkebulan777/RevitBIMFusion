# CLAUDE.md

Guidance for AI agents working in this repository.

## Project Overview

RevitBIMFusion — Revit add-in (2019–2026): BIM automation, export, WorkerBridge. Explicit composition in `AppServices`, handler-based commands, structured logging.

## Cross-Platform Compatibility

**All code MUST build on all target platforms.**

| Revit | TFM |
|---|---|
| 2019 | net47 |
| 2023–2024 | net48 |
| 2025–2026 | net8.0-windows |

- `#if NET5_0_OR_GREATER` — only for framework API differences, not for C# syntax.
- Local and pre-commit check — `Debug.R23`. CI (`build.yml`) builds the solution and runs tests on the matrix `Debug.R19` / `Debug.R23` / `Debug.R26` (`-warnaserror`).

### PolySharp — Single C# Syntax for All TFM

PolySharp 1.16.0 polyfills on net4x. Modern syntax (`arr[^1]`, `s[a..]`, records, `init`) is available everywhere.

**CS0518/CS0656:** do not rewrite syntax — verify `PolySharpExcludeGeneratedTypes` in `Directory.Build.targets` (must not exclude `System.Index`/`System.Range`).

## Build

```powershell
dotnet build -c "Debug.R19"   # net47
dotnet build -c "Debug.R23"   # net48
dotnet build -c "Debug.R26"   # net8.0-windows
```

Configurations: `Debug.R19`…`Release.R26` → Revit 2019–2026, defines `REVIT2019`…`REVIT2026`. F5 in Visual Studio launches Revit, add-in is deployed to AddIns.

**Working version — Revit 2023 (`Debug.R23`, net48).** Manual verification and debugging are conducted in 2023; other versions (2019/2025/2026) as needed. Deployment to AddIns is managed solely by the main project (`RevitBIMFusion.csproj`, `<DeployAddin>true</DeployAddin>`) — it packages the entire bundle and copies it to `%APPDATA%\Autodesk\Revit\Addins\<version>\`. Building an individual module (e.g. `AutoDimensionModule`) only places DLLs in `bin\` and **does not deploy** to AddIns. To test in Revit, build the main project:

```powershell
dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c "Debug.R23"   # deploys to Addins\2023\
```

If Revit is running during deployment, restart it so the updated DLL is loaded into memory.

**Release MSI** — WiX 4, one package per Revit year from the matching `Release.Rxx`. Details: [`Installer/AGENTS.md`](Installer/AGENTS.md).

```powershell
dotnet build RevitBIMFusion.sln -c Release.R23   # Output/ru-RU/RevitBIMFusion-*-Revit2023.msi
# signed: -p:SignThumbprint=<thumbprint>   or   -p:SignPfxPath=cert.pfx
```

## Tests

The only test project is `AutoDimensionModule.Tests` (xUnit). Tests always target a single TFM — **`net8.0`**: no multi-targeting, no Revit-version configurations, and no `#if REVIT20xx`. Only pure logic without Revit API dependencies is tested — module source files are linked via `<Compile Include>`. New tests must be added to this project; separate .NET test projects are not created. Run locally with `dotnet test AutoDimensionModule.Tests`, in CI on every matrix configuration `Debug.R19` / `Debug.R23` / `Debug.R26` (`build.yml`).

## Release Versioning & Changelog

- Versions follow SemVer 2.0.0 (`MAJOR.MINOR.PATCH[-SUFFIX]`) and are defined centrally in `Directory.Version.props`.
- Release notes and user-facing history are maintained in [`CHANGELOG.md`](CHANGELOG.md).
- Detailed release checklist: [`CONTRIBUTING.md → Release Versioning & Process`](CONTRIBUTING.md#release-versioning--process).

## Architecture

1. **Composition root:** `AppServices.Initialize()` — services, processors, `HandlerRegistry`.
2. **Commands:** `RevitApplicationCommand<THandler>` + `IApplicationCommandHandler` — single pattern. Details: [`Docs/Architecture.md`](Docs/Architecture.md).
3. **Composition:** without DI container; handler per execution, services reused.
4. **MVVM:** not used.

### Logging

- Directory: `~/Documents/RevitBIMFusion/`
- Startup: `RevitBIMFusion.log`
- Task: `Logs/{CommandText}/{RevitFileName} {CommandText}.log`
- Backend: `CommonUtils.Logging` (`AppLogger`), structured `ILogger<T>`

## Projects

**Read module `AGENTS.md` before editing a module.**

| Project | Role | Guide |
|---|---|---|
| `RevitBIMFusion` | Host: entry, ribbon, `AppServices` | [AGENTS.md](RevitBIMFusion/AGENTS.md) — startup, ribbon |
| `CommonUtils` | Logging, filesystem, Revit-free utilities | [AGENTS.md](CommonUtils/AGENTS.md) |
| `GeometryUtils` | Planar 2D geometry on `XYZ` (Revit API, like RevitUtils) | [AGENTS.md](GeometryUtils/AGENTS.md) — planar graph, contour |
| `RevitUtils` | Revit API helpers | [AGENTS.md](RevitUtils/AGENTS.md) — helpers, constraints |
| `DrawingExportModule` | PDF/DWG/NWC/IFC/DATA | [AGENTS.md](DrawingExportModule/AGENTS.md) — processors · [algorithm/paths](Docs/Export.md) |
| `WorkerBridge` | TaskFile/ResultFile XML | [AGENTS.md](WorkerBridge/AGENTS.md) — contract flow |
| `AutoDimensionModule` | Auto-dimension (ribbon only) | [AGENTS.md](AutoDimensionModule/AGENTS.md) — algorithm |
| `ProjectParametersExportModule` | Shared parameters export to FOP (ribbon only) | [Architecture](Docs/Architecture.md#projectparametersexportmodule) |
| `VerticalReinforcementModule` | Wall reinforcement (ribbon only) | [AGENTS.md](VerticalReinforcementModule/AGENTS.md) |
| `AutoDimensionModule.Tests` | xUnit pure logic tests (net8.0 only) | [Tests](#tests) |
| `Installer` | WiX 4 per-user MSI (one per Revit year, `%APPDATA%\…\Addins`) | [AGENTS.md](Installer/AGENTS.md) |

## Development

- Style: **MUST follow** [`STYLEGUIDE.md`](STYLEGUIDE.md). Primary coding rule: **Clear → simple → efficient** (see STYLEGUIDE, top section).
- **Update docs in the same commit** when changing public API, contract, or architecture. Stale docs = bug.
- Build config: `Directory.Version.props`, `Directory.Build.props`, `Directory.Packages.props`, `Directory.Build.targets`, `RevitBIMFusion.addin`.
- [`Docs/Architecture.md`](Docs/Architecture.md) — structure, commands, modules.
- [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md) — TaskFile/ResultFile XML contract.
- [`Docs/Export.md`](Docs/Export.md) — export algorithm (contract: paths, sheet naming, invariants).
- GitNexus code intelligence: [`AGENTS.md`](AGENTS.md).

<!-- gitnexus:start -->
# GitNexus — Code Intelligence

This project is indexed by GitNexus as **RevitBIMFusion** (2988 symbols, 8259 relationships, 245 execution flows).

> Index stale? Run `node .gitnexus/run.cjs analyze --index-only` from the project root — it auto-selects an available runner. No `.gitnexus/run.cjs` yet? Bootstrap with `npx`, `bunx`, or `pnpm dlx` — e.g. `bunx gitnexus@latest analyze` (npm 11 npx crash; #1939).

## Always Do

- **MUST run impact before editing.** Use `impact({target: "symbolName", direction: "upstream"})` or `node .gitnexus/run.cjs impact "symbolName" --direction upstream --repo .`; report callers, processes, and risk. Never substitute grep for graph analysis.
- **MUST analyze graph changes before committing.** Use `detect_changes({scope: "all"})` (MCP) or `node .gitnexus/run.cjs detect-changes --scope all --repo .` (CLI fallback). `partial: true` or `truncated: true` is not a clean check — a zero means unseen, not unaffected; re-run it. For regression review: `detect_changes({scope: "compare", base_ref: "master"})` or `node .gitnexus/run.cjs detect-changes --scope compare --base-ref "master" --repo .`.
- MUST warn on HIGH/CRITICAL `risk` pre-edit; never use `riskSharedAxes` to waive a HIGH/CRITICAL `risk` warning. Compare File/symbol: MCP File omits axes; Graph-RAG expands File.
- **MUST treat `risk: UNKNOWN` as unresolved, not as low.** An empty caller set is not evidence the symbol is unused — it can also mean the callers are not resolvable by the index (plain-object property access, dynamic dispatch, cross-language calls). `impact` pairs `UNKNOWN` with a `riskNote` saying so. Confirm with a text search before treating the symbol as safe to change or delete; do not proceed on the strength of a zero.
- **MUST use `query({search_query: "concept"})` for concepts/flows, `context({name: "symbolName"})` for a named symbol, or `impact` for blast radius, on read-only callers, dependencies, imports, or execution flow.** Graph first; text search only for empty/`UNKNOWN`/literals.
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

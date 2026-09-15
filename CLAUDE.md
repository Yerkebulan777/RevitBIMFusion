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

**Release MSI** (all Revit years, per-machine `%ProgramData%\Autodesk\Revit\Addins\<year>\`) — WiX 4, not part of `dotnet build RevitBIMFusion.sln`. Details: [`Installer/AGENTS.md`](Installer/AGENTS.md).

```powershell
dotnet build Installer/RevitBIMFusion.Installer.wixproj -c Release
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
| `Installer` | WiX 4 per-machine MSI (Revit 2019–2026) | [AGENTS.md](Installer/AGENTS.md) |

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

This project is indexed by GitNexus as **RevitBIMFusion** (2545 symbols, 6692 relationships, 207 execution flows). Use the GitNexus MCP tools to understand code, assess impact, and navigate safely.

> Index stale? Run `node .gitnexus/run.cjs analyze` from the project root — it auto-selects an available runner. No `.gitnexus/run.cjs` yet? `npx gitnexus analyze` (npm 11 crash → `npm i -g gitnexus`; #1939).

## Always Do

- **MUST run impact analysis before editing any symbol.** Before modifying a function, class, or method, run `impact({target: "symbolName", direction: "upstream"})` and report the blast radius (direct callers, affected processes, risk level) to the user.
- **MUST run `detect_changes()` before committing** to verify your changes only affect expected symbols and execution flows. For regression review, compare against the default branch: `detect_changes({scope: "compare", base_ref: "main"})`.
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
|---|---|
| `gitnexus://repo/RevitBIMFusion/context` | Codebase overview, check index freshness |
| `gitnexus://repo/RevitBIMFusion/clusters` | All functional areas |
| `gitnexus://repo/RevitBIMFusion/processes` | All execution flows |
| `gitnexus://repo/RevitBIMFusion/process/{name}` | Step-by-step execution trace |

## CLI

| Task | Read this skill file |
|---|---|
| Understand architecture / "How does X work?" | `.claude/skills/gitnexus/gitnexus-exploring/SKILL.md` |
| Blast radius / "What breaks if I change X?" | `.claude/skills/gitnexus/gitnexus-impact-analysis/SKILL.md` |
| Trace bugs / "Why is X failing?" | `.claude/skills/gitnexus/gitnexus-debugging/SKILL.md` |
| Rename / extract / split / refactor | `.claude/skills/gitnexus/gitnexus-refactoring/SKILL.md` |
| Tools, resources, schema reference | `.claude/skills/gitnexus/gitnexus-guide/SKILL.md` |
| Index, status, clean, wiki CLI commands | `.claude/skills/gitnexus/gitnexus-cli/SKILL.md` |

<!-- gitnexus:end -->

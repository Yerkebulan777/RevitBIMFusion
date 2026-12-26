# AGENTS.md

Revit 2019–2026 add-in for drawing export, WorkerBridge tasks, automatic dimensions (AutoDIM), and Navisworks clash review (ClashWorks). Composition is manual in `AppServices` without a DI container or MVVM ([Architecture](Docs/Architecture.md)). [STYLEGUIDE.md](STYLEGUIDE.md) prioritizes clarity, simplicity, and efficiency. Read a module's `AGENTS.md` before editing it.

## Build

Build all targets. Day-to-day target: **Revit 2023** (`Debug.R23`), also used by `npm run typecheck` (`-warnaserror`).

| Configuration | Revit | TFM            |
| ------------- | ----- | -------------- |
| `Debug.R19`   | 2019  | net47          |
| `Debug.R23`   | 2023  | net48          |
| `Debug.R24`   | 2024  | net48          |
| `Debug.R25`   | 2025  | net8.0-windows |
| `Debug.R26`   | 2026  | net8.0-windows |

- `Debug|Release.Rxx` sets `REVIT20xx`: `dotnet build -c "Debug.R23"`.
- Feature availability is compile-time: **Revit 2019 gets the Export commands only** (the other buttons are `#if !REVIT2019` in `RibbonPanelBuilder`); **Revit 2023+ gets every command**. Headless worker tasks are not gated. API-behavior differences stay `#if REVIT20xx` by API presence.
- CI ([build.yml](.github/workflows/build.yml)): `Debug.R19`, `Debug.R23`, `Debug.R26` with `-warnaserror` on pinned .NET SDK 10 (the code is C# 14; SDK 8 cannot compile it). Cloud or self-hosted runner: [CONTRIBUTING](CONTRIBUTING.md#ci-runner).
- Deploy: `dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c "Debug.R23"` copies the add-in to `%APPDATA%\Autodesk\Revit\Addins\<year>\` (`DeployAddin=true`; host project only). Restart Revit. Debug runs use the Russian UI (`/language RUS`).
- MSI: [Installer/AGENTS.md](Installer/AGENTS.md).
- PolySharp 1.16.0 supplies modern C# syntax on net47/net48. On CS0518 or CS0656, keep the syntax and do not exclude `System.Index` or `System.Range` in `Directory.Build.targets`.

## Tests

Four xUnit projects, one per owner. All are **`net8.0` only**, with no `#if REVIT20xx`, and compile their pure logic via `<Compile Include>`:

- `AutoDimensionModule.Tests`: AutoDIM, in folders by subdomain (`TextLayout/`, `Copy/`, `Perimeter/`, `Merging/`, `Planning/`, `DimLine/`, `Room/`, `Wall/`, `Dimension/`).
- `CommonUtils.Tests`, `ClashWorksModule.Tests`.
- `OtherModules.Tests`: GeometryUtils, RevitUtils, DrawingExportModule, FamilyAutoValidator, WorkerBridge, ElementInfo.

`TestSupport/` (Revit stubs, `TempDirectory`, `TestLogger`, `LoggingEnvironment`, `SolutionFolder`) is linked into every project. Add a test to the project of the module it checks. Run `npm test` (all four) or `dotnet test <Project>`; CI runs the solution tests on every configuration.

## Projects

| Project                                                | Role                                                                                      |
| ------------------------------------------------------ | ----------------------------------------------------------------------------------------- |
| [`RevitBIMFusion`](RevitBIMFusion/AGENTS.md)           | Host: entry point, ribbon, `AppServices`, COPY ID ([ElementInfo](Docs/ElementInfo.md))    |
| [`CommonUtils`](CommonUtils/AGENTS.md)                 | Logging, file system. No Revit API                                                        |
| [`GeometryUtils`](GeometryUtils/AGENTS.md)             | 2D planar geometry on `XYZ`                                                               |
| [`RevitUtils`](RevitUtils/AGENTS.md)                   | Revit API helpers. AutoDIM helpers are edited in place; the rest is a frozen zone         |
| [`DrawingExportModule`](DrawingExportModule/AGENTS.md) | PDF, DWG, NWC, IFC, DATA export · [Export](Docs/Export.md)                                |
| [`WorkerBridge`](WorkerBridge/AGENTS.md)               | TaskFile / ResultFile contract for headless tasks · [contract](Docs/BimPluginContract.md) |
| [`AutoDimensionModule`](AutoDimensionModule/AGENTS.md) | AutoDIM ribbon feature                                                                    |
| [`ClashWorksModule`](ClashWorksModule/AGENTS.md)       | Navisworks HTML reports and 3D review · [ClashWorks](Docs/ClashWorks.md)                  |
| `FamilyAutoValidator`                                  | Family checks through Family Manager · [FAMVAL](Docs/BimPluginContract.md#famval)         |
| [`Installer`](Installer/AGENTS.md)                     | WixSharp per-user MSI                                                                     |

## Logs

- Folder: `~/Documents/RevitBIMFusion/`; if the path is too long, `%TEMP%/RevitBIMFusion/`.
- Startup: `RevitBIMFusion pid-{PID}.log` is deleted after successful add-in startup if it contains no errors. Task: `Logs/{CommandText}/{RevitFileName} {CommandText} pid-{PID}.log`. AutoDIM: `Logs/DIM/`. ClashWorks: `Logs/CLASH/` (the log stays open between requests).
- The PID is stable per Revit instance. An earlier log is archived with its date; a taken name gets a ` (1)` suffix.
- Documents logs older than 3 days are deleted at logging start; `%TEMP%` logs stay until cleaned.

## Development

- Geometry math and Revit API calls live once: planar math in `GeometryUtils`, Revit API helpers in `RevitUtils`. Search both before writing one; do not copy it into a module.
- A change to the public API, a contract or the architecture updates the docs in the same commit. Stale docs are bugs.
- Config: `Directory.{Version,Build,Packages}.props`, `Directory.Build.targets`, `global.json` (SDK 10.x, pinned like CI), `RevitBIMFusion/RevitBIMFusion.addin`. Releases: [CONTRIBUTING](CONTRIBUTING.md#release-versioning--process), [CHANGELOG](CHANGELOG.md).
- Git: commit and push straight to `master`; never force-push it. The global Stop hook (`~/.claude/hooks/auto-merge-master.sh`) merges every branch except `pr/*` into `master` at turn end and returns uncommitted changes or conflicts to the agent. For a PR, use `pr/<topic>`.
- PRs: no `subscribe_pr_activity`, no `send_later`; the user watches CI and reviews.
- Shipped behaviour is reverted only with confirmation. If a change looks critical, explain the problem first.

<!-- gitnexus:start -->

# GitNexus — Code Intelligence

Indexed as **RevitBIMFusion** (7909 nodes, 34882 edges, 669 flows; flows are capped, so a missing flow is not a missing path). Stale index: `node .gitnexus/run.cjs analyze --index-only`. No `run.cjs`: `npx`, `bunx` or `pnpm dlx gitnexus@latest analyze` (npm 11 `npx` crashes, #1939).

## Always

- **Before editing a symbol, run impact:** `impact({target, direction: "upstream"})` or `node .gitnexus/run.cjs impact "X" --direction upstream --repo .`. Report callers, processes, risk. Graph first, not grep. `mode: "pdg"` (+ `line`) adds statement-level `affectedStatements` (needs the `--pdg` layer; without it the result is UNKNOWN).
- **Before committing, run `detect_changes({scope: "all"})`** (CLI: `detect-changes --scope all --repo .`). For regression review: `scope: "compare", base_ref: "master"`. `partial` or `truncated` is not clean: re-run it.
- Warn on HIGH/CRITICAL `risk` before editing; `riskSharedAxes` never waives it.
- **`risk: UNKNOWN` is unresolved, not low.** An empty caller set may mean the index cannot resolve the callers (dynamic dispatch, property access, cross-language). Confirm by text search before treating a symbol as safe to change or delete.
- Read-only questions: `query({search_query})` for concepts and flows, `context({name})` for one symbol, `impact` for blast radius. Text search only for empty/UNKNOWN results and literals.
- `explain({target})`: taint findings (source→sink, needs `--pdg`). `pdg_query({mode: "controls", target})`: under what condition X runs. `pdg_query({mode: "flows", target, variable})`: where Y flows.

## Never

- Edit a function, class or method before impact analysis.
- Ignore HIGH/CRITICAL risk, or read UNKNOWN as all-clear.
- Rename with find-and-replace; use `rename`.
- Commit before change analysis.

## Resources

`gitnexus://repo/RevitBIMFusion/` + `context` (overview, index freshness) · `clusters` · `processes` · `process/{name}` (step trace).

## CLI skills

Read the matching `.agents/skills/<name>/SKILL.md`: `gitnexus-exploring` (how X works), `gitnexus-impact-analysis` (what breaks), `gitnexus-debugging` (why X fails), `gitnexus-refactoring` (rename, extract, split), `gitnexus-guide` (tools, schema), `gitnexus-cli` (index, status, clean, wiki).

<!-- gitnexus:end -->

## Agent skills

- Issues: GitHub Issues in `Yerkebulan777/RevitBIMFusion` ([issue-tracker](Docs/agents/issue-tracker.md)). Triage labels `needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`: [triage-labels](Docs/agents/triage-labels.md).
- Domain docs (single context): [GLOSSARY.md](GLOSSARY.md), [Docs/adr/](Docs/adr/), [domain](Docs/agents/domain.md).

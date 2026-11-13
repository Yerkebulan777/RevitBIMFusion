# AGENTS.md

Revit add-in for Revit 2019–2026: drawing export, WorkerBridge tasks, and automatic dimensions (AutoDIM). Composition is manual in `AppServices`. There is no DI container and no MVVM ([Architecture](Docs/Architecture.md)). Code rules: [STYLEGUIDE.md](STYLEGUIDE.md) (**clear → simple → efficient**). Before you edit a module, read its `AGENTS.md`.

## Build

Build all targets. The day-to-day target is **Revit 2023** (`Debug.R23`), which `npm run typecheck` also uses.

| Configuration | Revit | TFM            |
| ------------- | ----- | -------------- |
| `Debug.R19`   | 2019  | net47          |
| `Debug.R23`   | 2023  | net48          |
| `Debug.R24`   | 2024  | net48          |
| `Debug.R25`   | 2025  | net8.0-windows |
| `Debug.R26`   | 2026  | net8.0-windows |

- `Debug|Release.Rxx` sets `REVIT20xx`. Example: `dotnet build -c "Debug.R23"`.
- CI ([build.yml](.github/workflows/build.yml)) builds `Debug.R19`, `Debug.R23` and `Debug.R26` with `-warnaserror`, using the pinned .NET SDK 10. The code uses C# 14, which SDK 8 cannot compile. CI runs on a cloud or self-hosted runner ([CONTRIBUTING](CONTRIBUTING.md#ci-runner)).
- Host deploy: `dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c "Debug.R23"` copies the add-in to `%APPDATA%\Autodesk\Revit\Addins\<year>\` (`DeployAddin=true`). Restart Revit. Only the host project deploys. Debug runs use the Russian Revit UI (`/language RUS`).
- MSI: [Installer/AGENTS.md](Installer/AGENTS.md).

### PolySharp

PolySharp 1.16.0 provides modern C# syntax on net47 and net48. If you get CS0518 or CS0656, do not rewrite the syntax. Do not exclude `System.Index` or `System.Range` in `Directory.Build.targets`.

## Tests

One test project: `AutoDimensionModule.Tests` (xUnit, **`net8.0` only**, no `#if REVIT20xx`). It compiles pure logic through `<Compile Include>`. Put new tests there. Run `dotnet test AutoDimensionModule.Tests`. CI runs the solution tests on every configuration.

## Projects

| Project               | Role                                                                              | Guide                                                                      |
| --------------------- | --------------------------------------------------------------------------------- | -------------------------------------------------------------------------- |
| `RevitBIMFusion`      | Host: entry point, ribbon, `AppServices`                                          | [AGENTS](RevitBIMFusion/AGENTS.md)                                         |
| `CommonUtils`         | Logging and file system. No Revit API                                             | [AGENTS](CommonUtils/AGENTS.md)                                            |
| `GeometryUtils`       | 2D planar geometry on `XYZ`                                                       | [AGENTS](GeometryUtils/AGENTS.md)                                          |
| `RevitUtils`          | Revit API helpers. AutoDIM helpers are edited in place; the rest is a frozen zone | [AGENTS](RevitUtils/AGENTS.md)                                             |
| `DrawingExportModule` | PDF, DWG, NWC, IFC, DATA export                                                   | [AGENTS](DrawingExportModule/AGENTS.md) · [Export](Docs/Export.md)         |
| `WorkerBridge`        | TaskFile / ResultFile contract for headless tasks                                 | [AGENTS](WorkerBridge/AGENTS.md) · [contract](Docs/BimPluginContract.md)   |
| `AutoDimensionModule` | AutoDIM ribbon feature                                                            | [AGENTS](AutoDimensionModule/AGENTS.md)                                    |
| `ElementInfoModule`   | PARAMS: copies element data to the clipboard                                      | [AGENTS](ElementInfoModule/AGENTS.md) · [ElementInfo](Docs/ElementInfo.md) |
| `Installer`           | WiX 4 per-user MSI                                                                | [AGENTS](Installer/AGENTS.md)                                              |

## Logs

- Folder: `~/Documents/RevitBIMFusion/` (`~` is your Documents folder). If that path is too long, `%TEMP%/RevitBIMFusion/` is used instead.
- Startup log: `RevitBIMFusion pid-{PID}.log`.
- Task log: `Logs/{CommandText}/{RevitFileName} {CommandText} pid-{PID}.log`.
- The PID is stable for one Revit instance. A log from an earlier run is archived with its date. If the name is taken, the new file gets a ` (1)` suffix.
- Logs in Documents older than 3 days are deleted when logging starts. Logs in `%TEMP%` are kept until the system or you clean them up.

## Development

- A change to the public API, a contract or the architecture must update the docs in the same commit. Stale docs are bugs.
- Config files: `Directory.{Version,Build,Packages}.props`, `Directory.Build.targets`, `global.json` (SDK 10.x, pinned like CI so a local RC SDK does not drift), and `RevitBIMFusion/RevitBIMFusion.addin`. Release steps: [CONTRIBUTING](CONTRIBUTING.md#release-versioning--process) and [CHANGELOG](CHANGELOG.md).
- Git: committing and pushing straight to `master` is allowed. A global Stop hook (`~/.claude/hooks/auto-merge-master.sh`) merges every branch except `pr/*` into `master` when a turn ends. Uncommitted changes or a merge conflict are sent back to the agent. For a PR, use a `pr/<topic>` branch. Never force-push `master`.
- PRs: do not subscribe to PR events (`subscribe_pr_activity`) or schedule checks (`send_later`). The user watches CI and reviews.
- Never revert shipped behaviour without confirmation. If a change looks critical, explain the problem first.

<!-- gitnexus:start -->

# GitNexus — Code Intelligence

This project is indexed by GitNexus as **RevitBIMFusion** (32787 symbols, 86791 relationships, 852 execution flows).

> Index stale? Run `node .gitnexus/run.cjs analyze --index-only` from the project root — it auto-selects an available runner. No `.gitnexus/run.cjs` yet? Bootstrap with `npx`, `bunx`, or `pnpm dlx` — e.g. `bunx gitnexus@latest analyze` (npm 11 npx crash; #1939).

## Always Do

- **MUST run impact before editing.** Use `impact({target: "symbolName", direction: "upstream"})` or `node .gitnexus/run.cjs impact "symbolName" --direction upstream --repo .`; report callers, processes, and risk. Never substitute grep for graph analysis. For unified PDG impact, add `mode: "pdg"` with optional `line: <N>` — it returns statement-level `affectedStatements` over CDG + REACHING_DEF and inter-procedural symbols in `interproceduralByDepth`/`byDepth`; no-layer/degraded PDG results are UNKNOWN-risk notes (`--pdg` layer). CLI equivalent: `node .gitnexus/run.cjs impact "symbolName" --direction upstream --mode pdg --line <N> --repo .`.
- **MUST analyze graph changes before committing.** Use `detect_changes({scope: "all"})` (MCP) or `node .gitnexus/run.cjs detect-changes --scope all --repo .` (CLI fallback). `partial: true` or `truncated: true` is not a clean check — a zero means unseen, not unaffected; re-run it. For regression review: `detect_changes({scope: "compare", base_ref: "master"})` or `node .gitnexus/run.cjs detect-changes --scope compare --base-ref "master" --repo .`.
- MUST warn on HIGH/CRITICAL `risk` pre-edit; never use `riskSharedAxes` to waive a HIGH/CRITICAL `risk` warning. Compare File/symbol: MCP File omits axes; Graph-RAG expands File.
- **MUST treat `risk: UNKNOWN` as unresolved, not as low.** An empty caller set is not evidence the symbol is unused — it can also mean the callers are not resolvable by the index (plain-object property access, dynamic dispatch, cross-language calls). `impact` pairs `UNKNOWN` with a `riskNote` saying so. Confirm with a text search before treating the symbol as safe to change or delete; do not proceed on the strength of a zero.
- **MUST use `query({search_query: "concept"})` for concepts/flows, `context({name: "symbolName"})` for a named symbol, or `impact` for blast radius, on read-only callers, dependencies, imports, or execution flow.** Graph first; text search only for empty/`UNKNOWN`/literals.
- For security review, `explain({target: "fileOrSymbol"})` lists taint findings (source→sink flows; needs `analyze --pdg`).
- For control/data dependence, `pdg_query({mode: "controls", target: "fileOrSymbol"})` answers "under what condition does X run?" (CDG, incl. guard clauses) and `pdg_query({mode: "flows", target, variable})` traces "where does variable Y flow?" (REACHING_DEF). `--pdg` layer.

## Never Do

- NEVER edit a function, class, or method before MCP/CLI impact analysis.
- NEVER ignore HIGH or CRITICAL risk warnings from impact analysis, and never read `UNKNOWN` as an all-clear — it means the walk could not answer, which is the one verdict that requires confirming by other means.
- NEVER rename symbols with find-and-replace — use `rename` which understands the call graph.
- NEVER commit before MCP/CLI graph change analysis.

## Resources

| Resource                                        | Use for                                  |
| ----------------------------------------------- | ---------------------------------------- |
| `gitnexus://repo/RevitBIMFusion/context`        | Codebase overview, check index freshness |
| `gitnexus://repo/RevitBIMFusion/clusters`       | All functional areas                     |
| `gitnexus://repo/RevitBIMFusion/processes`      | All execution flows                      |
| `gitnexus://repo/RevitBIMFusion/process/{name}` | Step-by-step execution trace             |

## CLI

| Task                                         | Read this skill file                               |
| -------------------------------------------- | -------------------------------------------------- |
| Understand architecture / "How does X work?" | `.agents/skills/gitnexus-exploring/SKILL.md`       |
| Blast radius / "What breaks if I change X?"  | `.agents/skills/gitnexus-impact-analysis/SKILL.md` |
| Trace bugs / "Why is X failing?"             | `.agents/skills/gitnexus-debugging/SKILL.md`       |
| Rename / extract / split / refactor          | `.agents/skills/gitnexus-refactoring/SKILL.md`     |
| Tools, resources, schema reference           | `.agents/skills/gitnexus-guide/SKILL.md`           |
| Index, status, clean, wiki CLI commands      | `.agents/skills/gitnexus-cli/SKILL.md`             |

<!-- gitnexus:end -->

## Agent skills

- Issues: GitHub Issues in `Yerkebulan777/RevitBIMFusion`. See [Docs/agents/issue-tracker.md](Docs/agents/issue-tracker.md).
- Triage labels (`needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`): [Docs/agents/triage-labels.md](Docs/agents/triage-labels.md).
- Domain docs (single context): root [GLOSSARY.md](GLOSSARY.md) and [Docs/adr/](Docs/adr/). See [Docs/agents/domain.md](Docs/agents/domain.md).

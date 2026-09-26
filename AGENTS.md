# AGENTS.md

Код: [`STYLEGUIDE.md`](STYLEGUIDE.md) (**Clear → simple → efficient**). Перед правкой модуля — его `AGENTS.md`.

Revit add-in 2019–2026: экспорт, WorkerBridge, авторазмеры. Композиция — `AppServices`, без DI-контейнера и без MVVM ([`Docs/Architecture.md`](Docs/Architecture.md)).

## Cross-Platform Compatibility

**Все цели должны собираться.**

| Revit | TFM |
|---|---|
| 2019 | net47 |
| 2023–2024 | net48 |
| 2025–2026 | net8.0-windows |

- `#if NET5_0_OR_GREATER` — только для API фреймворка, не для синтаксиса C#.
- Локально и pre-commit — `Debug.R23`. CI (`build.yml`): `Debug.R19` / `Debug.R23` / `Debug.R26` (`-warnaserror`).
- PolySharp 1.16.0 даёт современный синтаксис на net4x. CS0518/CS0656 — не переписывать синтаксис; в `Directory.Build.targets` не исключать `System.Index` / `System.Range`.

## Build

```powershell
dotnet build -c "Debug.R19"   # net47
dotnet build -c "Debug.R23"   # net48
dotnet build -c "Debug.R26"   # net8.0-windows
```

`Debug.R19`…`Release.R26` → Revit 2019–2026, defines `REVIT2019`…`REVIT2026`. Рабочая версия — **Revit 2023** (`Debug.R23`).

В AddIns деплоит только хост (`RevitBIMFusion.csproj`, `<DeployAddin>true</DeployAddin>`) → `%APPDATA%\Autodesk\Revit\Addins\<year>\`. Сборка модуля кладёт DLL в `bin\`, не в AddIns. Revit во время деплоя — перезапустить.

```powershell
dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c "Debug.R23"
```

MSI: [`Installer/AGENTS.md`](Installer/AGENTS.md).

## Tests

Единственный проект — `AutoDimensionModule.Tests` (xUnit, **только `net8.0`**): без мульти-TFM, без `#if REVIT20xx`, только чистая логика (`<Compile Include>`). Новые тесты — сюда. `dotnet test AutoDimensionModule.Tests`; CI — на каждой матрице.

## Projects

| Project | Role | Guide |
|---|---|---|
| `RevitBIMFusion` | Host: entry, ribbon, `AppServices` | [AGENTS.md](RevitBIMFusion/AGENTS.md) |
| `CommonUtils` | Logging, filesystem | [AGENTS.md](CommonUtils/AGENTS.md) |
| `GeometryUtils` | Planar 2D on `XYZ` | [AGENTS.md](GeometryUtils/AGENTS.md) |
| `RevitUtils` | Revit API helpers (frozen zone) | [AGENTS.md](RevitUtils/AGENTS.md) |
| `DrawingExportModule` | PDF/DWG/NWC/IFC/DATA | [AGENTS.md](DrawingExportModule/AGENTS.md) · [Export.md](Docs/Export.md) |
| `WorkerBridge` | TaskFile/ResultFile | [AGENTS.md](WorkerBridge/AGENTS.md) · [contract](Docs/BimPluginContract.md) |
| `AutoDimensionModule` | AutoDIM ribbon | [AGENTS.md](AutoDimensionModule/AGENTS.md) |
| `ElementInfoModule` | INFO → clipboard | [AGENTS.md](ElementInfoModule/AGENTS.md) · [ElementInfo.md](Docs/ElementInfo.md) |
| `AutoDimensionModule.Tests` | xUnit net8.0 | [Tests](#tests) |
| `Installer` | WiX 4 per-user MSI | [AGENTS.md](Installer/AGENTS.md) |

Лог: `~/Documents/RevitBIMFusion/` — startup `RevitBIMFusion.log`, задача `Logs/{CommandText}/{RevitFileName} {CommandText}.log`.

## Development

- Смена public API / контракта / архитектуры — документация в том же коммите (stale docs = bug).
- Конфиг: `Directory.Version.props`, `Directory.Build.props`, `Directory.Packages.props`, `Directory.Build.targets`, `RevitBIMFusion.addin`.
- Релиз: [`CHANGELOG.md`](CHANGELOG.md), [`CONTRIBUTING.md`](CONTRIBUTING.md#release-versioning--process).
- Git: коммит и push — прямо в `master`, без отдельных веток и PR, если пользователь не попросил иное. Force-push в `master` запрещён.
- PR: на события PR не подписываться (`subscribe_pr_activity`) и не планировать проверки PR (`send_later`, триггеры) — CI и ревью пользователь смотрит сам.
- Реализованное не откатывать без подтверждения пользователя (кроме критичных ошибок — сначала объяснить).

<!-- gitnexus:start -->
# GitNexus — Code Intelligence

This project is indexed by GitNexus as **RevitBIMFusion** (3342 symbols, 9688 relationships, 276 execution flows).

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

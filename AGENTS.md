# AGENTS.md

Revit add-in 2019–2026: экспорт, WorkerBridge, авторазмеры. Композиция — `AppServices`, без DI и MVVM ([`Docs/Architecture.md`](Docs/Architecture.md)). Код — [`STYLEGUIDE.md`](STYLEGUIDE.md) (**Clear → simple → efficient**); перед правкой модуля — его `AGENTS.md`.

## Build

Собираются все цели. Рабочая — **Revit 2023** (`Debug.R23`, локально и в `npm run typecheck`). CI (`build.yml`) — R19 / R23 / R26 с `-warnaserror` и SDK 10: код на C# 14, на SDK 8 R19/R23 не собираются. Раннер облачный или свой ([`CONTRIBUTING.md`](CONTRIBUTING.md#ci-runner)).

| Конфигурация | Revit | TFM            |
| ------------ | ----- | -------------- |
| `Debug.R19`  | 2019  | net47          |
| `Debug.R23`  | 2023  | net48          |
| `Debug.R24`  | 2024  | net48          |
| `Debug.R25`  | 2025  | net8.0-windows |
| `Debug.R26`  | 2026  | net8.0-windows |

`Debug|Release.Rxx` задаёт `REVIT20xx`. Сборка: `dotnet build -c "Debug.R23"`.

- `#if NET5_0_OR_GREATER` — только для API фреймворка, не для синтаксиса C#.
- PolySharp 1.16.0 даёт новый синтаксис на net4x; при CS0518/CS0656 синтаксис не переписывать, `System.Index`/`System.Range` в `Directory.Build.targets` не исключать.
- В AddIns (`%APPDATA%\Autodesk\Revit\Addins\<year>\`) деплоит только хост: `dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c "Debug.R23"` (`<DeployAddin>true</DeployAddin>`), Revit перезапустить.
- MSI — [`Installer/AGENTS.md`](Installer/AGENTS.md).

## Tests

Один проект — `AutoDimensionModule.Tests` (xUnit, **только `net8.0`**, без `#if REVIT20xx`): чистая логика через `<Compile Include>`. Новые тесты — сюда. `dotnet test AutoDimensionModule.Tests`; CI — на каждой матрице.

## Projects

| Project               | Role                                                                              | Guide                                                                      |
| --------------------- | --------------------------------------------------------------------------------- | -------------------------------------------------------------------------- |
| `RevitBIMFusion`      | Host: entry, ribbon, `AppServices`                                                | [AGENTS](RevitBIMFusion/AGENTS.md)                                         |
| `CommonUtils`         | Logging, filesystem                                                               | [AGENTS](CommonUtils/AGENTS.md)                                            |
| `GeometryUtils`       | Planar 2D on `XYZ`                                                                | [AGENTS](GeometryUtils/AGENTS.md)                                          |
| `RevitUtils`          | Revit API helpers. Хелперы авторазмера правятся на месте; остальное — frozen zone | [AGENTS](RevitUtils/AGENTS.md)                                             |
| `DrawingExportModule` | PDF/DWG/NWC/IFC/DATA                                                              | [AGENTS](DrawingExportModule/AGENTS.md) · [Export](Docs/Export.md)         |
| `WorkerBridge`        | TaskFile/ResultFile                                                               | [AGENTS](WorkerBridge/AGENTS.md) · [contract](Docs/BimPluginContract.md)   |
| `AutoDimensionModule` | AutoDIM ribbon                                                                    | [AGENTS](AutoDimensionModule/AGENTS.md)                                    |
| `ElementInfoModule`   | PARAMS → clipboard                                                                | [AGENTS](ElementInfoModule/AGENTS.md) · [ElementInfo](Docs/ElementInfo.md) |
| `Installer`           | WiX 4 per-user MSI                                                                | [AGENTS](Installer/AGENTS.md)                                              |

Лог: `~/Documents/RevitBIMFusion/` — `RevitBIMFusion pid-{PID}.log` (старт), `Logs/{CommandText}/{RevitFileName} {CommandText} pid-{PID}.log` (задача); идентификатор стабилен в экземпляре Revit; прошлый прогон — с датой, при занятом имени — с суффиксом ` (1)`. Если путь слишком длинный, вместо `~/Documents/RevitBIMFusion/` используется `%TEMP%/RevitBIMFusion/`. Логи в Documents старше 3 дней удаляются при следующей инициализации; в `%TEMP%` они остаются до системной или ручной очистки.

## Development

- Смена public API, контракта или архитектуры — документация в том же коммите (stale docs = bug).
- Конфиг: `Directory.{Version,Build,Packages}.props`, `Directory.Build.targets`, `global.json` (SDK 10.x, как в CI — пин, чтобы локальный RC-SDK не расходился), `RevitBIMFusion.addin`. Релиз: [`CHANGELOG.md`](CHANGELOG.md), [`CONTRIBUTING.md`](CONTRIBUTING.md#release-versioning--process).
- Git: коммит и push прямо в `master` допустимы; ветка (кроме `pr/*`) в конце хода вливается в `master` глобальным Stop-хуком `~/.claude/hooks/auto-merge-master.sh` — незакоммиченное или конфликт хук вернёт агенту. Нужен PR — ветка `pr/<тема>`. Force-push в `master` запрещён.
- PR: не подписываться на события (`subscribe_pr_activity`) и не планировать проверки (`send_later`) — CI и ревью смотрит пользователь.
- Реализованное не откатывать без подтверждения; критичную ошибку — сначала объяснить.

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

- Issues — GitHub Issues Yerkebulan777/RevitBIMFusion: `docs/agents/issue-tracker.md`.
- Triage labels (`needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`): `docs/agents/triage-labels.md`.
- Domain docs (single-context, root `GLOSSARY.md` и `docs/adr/`): `docs/agents/domain.md`.

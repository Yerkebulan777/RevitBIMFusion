# AGENTS.md

Revit add-in 2019–2026: экспорт, WorkerBridge, авторазмеры. Композиция — `AppServices`, без DI и MVVM ([`Docs/Architecture.md`](Docs/Architecture.md)). Код — [`STYLEGUIDE.md`](STYLEGUIDE.md) (**Clear → simple → efficient**); перед правкой модуля — его `AGENTS.md`.

## Build

**Собираются все цели.** Рабочая — **Revit 2023** (`Debug.R23`, локально и pre-commit); CI (`build.yml`) — R19 / R23 / R26 с `-warnaserror`; раннер — облачный или свой ([`CONTRIBUTING.md`](CONTRIBUTING.md#ci-runner)).

| Конфигурация | Revit | TFM |
|---|---|---|
| `Debug.R19` | 2019 | net47 |
| `Debug.R23` | 2023–2024 | net48 |
| `Debug.R26` | 2025–2026 | net8.0-windows |

`Debug|Release.Rxx` задаёт `REVIT20xx`. Сборка: `dotnet build -c "Debug.R23"`.

- `#if NET5_0_OR_GREATER` — только для API фреймворка, не для синтаксиса C#.
- PolySharp 1.16.0 даёт новый синтаксис на net4x. При CS0518/CS0656 синтаксис не переписывать; `System.Index` / `System.Range` в `Directory.Build.targets` не исключать.
- В AddIns (`%APPDATA%\Autodesk\Revit\Addins\<year>\`) деплоит только хост: `dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c "Debug.R23"` (`<DeployAddin>true</DeployAddin>`), Revit перезапустить. Модули кладут DLL в `bin\`.
- MSI — [`Installer/AGENTS.md`](Installer/AGENTS.md).

## Tests

Один проект — `AutoDimensionModule.Tests` (xUnit, **только `net8.0`**, без `#if REVIT20xx`): чистая логика через `<Compile Include>`. Новые тесты — сюда. `dotnet test AutoDimensionModule.Tests`; CI — на каждой матрице.

## Projects

| Project | Role | Guide |
|---|---|---|
| `RevitBIMFusion` | Host: entry, ribbon, `AppServices` | [AGENTS](RevitBIMFusion/AGENTS.md) |
| `CommonUtils` | Logging, filesystem | [AGENTS](CommonUtils/AGENTS.md) |
| `GeometryUtils` | Planar 2D on `XYZ` | [AGENTS](GeometryUtils/AGENTS.md) |
| `RevitUtils` | Revit API helpers. Хелперы авторазмера правятся на месте; остальное — frozen zone | [AGENTS](RevitUtils/AGENTS.md) |
| `DrawingExportModule` | PDF/DWG/NWC/IFC/DATA | [AGENTS](DrawingExportModule/AGENTS.md) · [Export](Docs/Export.md) |
| `WorkerBridge` | TaskFile/ResultFile | [AGENTS](WorkerBridge/AGENTS.md) · [contract](Docs/BimPluginContract.md) |
| `AutoDimensionModule` | AutoDIM ribbon | [AGENTS](AutoDimensionModule/AGENTS.md) |
| `ElementInfoModule` | INFO → clipboard | [AGENTS](ElementInfoModule/AGENTS.md) · [ElementInfo](Docs/ElementInfo.md) |
| `Installer` | WiX 4 per-user MSI | [AGENTS](Installer/AGENTS.md) |

Лог: `~/Documents/RevitBIMFusion/` — `RevitBIMFusion.log` (старт), `Logs/{CommandText}/{RevitFileName} {CommandText}.log` (задача).

## Development

- Смена public API, контракта или архитектуры — документация в том же коммите (stale docs = bug).
- Конфиг: `Directory.{Version,Build,Packages}.props`, `Directory.Build.targets`, `RevitBIMFusion.addin`. Релиз: [`CHANGELOG.md`](CHANGELOG.md), [`CONTRIBUTING.md`](CONTRIBUTING.md#release-versioning--process).
- Git: коммит и push прямо в `master`, без веток и PR, если пользователь не попросил иное. Force-push в `master` запрещён.
- Stop-хук [`.claude/hooks/auto-merge-master.sh`](.claude/hooks/auto-merge-master.sh) (`.claude/settings.json`): на ветке `claude/*` в конце хода вливает её в `master` (или `main`) — merge без rebase, push без force. Незакоммиченные правки или конфликт — хук возвращает сообщение агенту: закоммитить / разрешить конфликт.
- PR: не подписываться на события (`subscribe_pr_activity`) и не планировать проверки (`send_later`, триггеры) — CI и ревью пользователь смотрит сам.
- Реализованное не откатывать без подтверждения пользователя; критичную ошибку — сначала объяснить.

<!-- gitnexus:start -->
## GitNexus

Индекс **RevitBIMFusion**. Устарел — `node .gitnexus/run.cjs analyze --index-only` (нет `run.cjs` — `npx gitnexus@latest analyze`). MCP-инструмент или CLI `node .gitnexus/run.cjs <cmd> --repo .`:

- **До правки** функции, класса или метода — `impact` (`--direction upstream`); доложить вызывающих, процессы и риск. HIGH/CRITICAL — предупредить; `riskSharedAxes` его не снимает. Неоднозначное имя — уточнить `-f <file>` или `--uid`.
- **`UNKNOWN` ≠ LOW**: пустой список вызывающих не доказывает, что символ не используется (динамический вызов, доступ через свойство). Подтвердить текстовым поиском.
- **До коммита** — `detect_changes` (`--scope all`; регрессия — `--scope compare --base-ref master`). `partial`/`truncated` — не чистая проверка, повторить.
- Чтение: `query` — концепции и потоки, `context` — символ, `impact` — радиус. Граф первым, текстовый поиск — для пустого/`UNKNOWN`/литералов. Безопасность — `explain` (нужен `analyze --pdg`).
- Переименование — только `rename`, не find-and-replace.
- Ресурсы: `gitnexus://repo/RevitBIMFusion/{context,clusters,processes,process/{name}}`.
<!-- gitnexus:end -->

## Agent skills

### Issue tracker

Issues live in GitHub Issues for Yerkebulan777/RevitBIMFusion. See `docs/agents/issue-tracker.md`.

### Triage labels

Five default roles: `needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`. See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: root `CONTEXT.md` and `docs/adr/`. See `docs/agents/domain.md`.

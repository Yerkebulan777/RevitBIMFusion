# Roadmap

## Status

The project is under active development until `v1.0`. APIs and the JSON contract are considered unstable until the first stable release.

Every PR must be manually verified on the three key configurations:

```powershell
dotnet build -c "Debug.R19"   # Revit 2019 / .NET Framework 4.7
dotnet build -c "Debug.R23"   # Revit 2023 / .NET Framework 4.8
dotnet build -c "Debug.R26"   # Revit 2026 / .NET 8.0-windows
```

These configurations cover all three runtime platforms. Skipping any of them blocks the PR.

---

## Current Focus

| Priority | Track | Risk | Scope |
|----------|-------|------|-------|
| 1 | WorkerBridge contract sync | High | Synchronize DTOs, JSON Schema, and retry/timeout semantics with TelegramBot |
| 2 | Security & input validation | High | Restrict trust in `TaskFile`, paths, and input files |
| 3 | Process quality | Medium | Finish PR/issue templates, CODEOWNERS, and installation docs |
| 4 | RevitUtils modernization | Medium | Gradually replace manual Revit API boilerplate with `Nice3point.Revit.Extensions` |
| 5 | Observability | Low | Add production metrics and tracing for headless mode |

---

## Before v1.0

### WorkerBridge Contract Sync

- [ ] Synchronize the `TaskFile` DTO with TelegramBot: `contractVersion`, `commandId`, `commandText`, `filePath`, `resultFilePath`, `options`.
- [ ] Synchronize the `ResultFile` DTO with TelegramBot: `contractVersion`, `status`, `errorMessage`, `errorDetails`, `outputFiles`.
- [ ] Lock down shared enum/casing for `status`: `done`, `failed`, `cancelled`.
- [ ] Wire `Docs/TaskFile.schema.json` and `Docs/ResultFile.schema.json` into validation on both sides.
- [ ] Agree on TelegramBot behavior for `NotImplemented:` errors: unsupported commands must not be retried.
- [ ] Agree on timeout/retry policy: base timeout, backoff, and separate limits for long-running exports.
- [ ] Verify Revit CLI startup: `/command "{CommandText}" "{FilePath}" "{TaskFilePath}"`, paths with spaces, and UNC paths.
- [ ] Lock down cancelled semantics: user cancellation in manual debug must not look like a hung production worker.

**Done when:** DTOs and schemas match in both repositories, edge cases are converted into closed tasks or TelegramBot issues, and production retry does not mask expected errors.

### Security & Input Validation

- [ ] Validate `TaskFile` and `ResultFile` with JSON Schema, not only manual guard clauses.
- [ ] Limit `TaskFile` size, for example `<= 1 MB`, before deserialization.
- [ ] Normalize `taskFilePath` in `WorkerCommandHandler.ResolveTaskFilePath` and restrict the allowed directory in production mode.
- [ ] Validate `task.ResultFilePath`: absolute Windows path, allowed directory, no device paths.
- [ ] Validate the `.rvt` input more deeply than extension: existence, availability, expected Revit file, or safe fallback.
- [ ] Explicitly validate `WorkerBridge.ExecutorType`: only `Production` and `Mock` are allowed; unknown values must be logged as configuration errors.
- [ ] Decide the `TaskFile.options` policy: which keys are officially supported, ignored, or forbidden.

**Done when:** untrusted JSON and paths cannot make the add-in read/write outside the allowed scenario, and TelegramBot receives a structured error instead of a timeout.

### Process Quality

- [ ] Add `.github/PULL_REQUEST_TEMPLATE.md` with these sections: Summary, Related issue, Type of change, Test plan, 3-platform build, BimPluginContract impact.
- [ ] Add `.github/ISSUE_TEMPLATE/bug_report.md`.
- [ ] Add `.github/ISSUE_TEMPLATE/feature_request.md`.
- [ ] Add `CODEOWNERS` for key areas: `RevitUtils/`, `ExportModule/`, `WorkerBridge/`, `Docs/`.
- [ ] Add `Docs/INSTALLATION.md`: per-user/per-machine install, `.addin` manifest, manual testing, MSIX as an option.
- [ ] Decide whether `CHANGELOG.md` is needed. If yes, add it and lock down the format; if no, remove references to it from the PR process.

**Done when:** a new PR can be reviewed from templates without verbal agreements, and installation is documented separately from the user guide.

### RevitUtils Modernization

- [ ] `RevitUtils/Helpers/ParameterHelper.cs`: replace manual instance/type parameter lookup with `FindParameter`, preserving API backward compatibility.
- [ ] `RevitUtils/Helpers/CollectorHelper.cs`: replace manual `FilteredElementCollector` boilerplate with `CollectElements()` where it is cross-TFM compatible.
- [ ] `RevitUtils/Helpers/ViewHelper.cs`: gradually migrate view type/view lookup to `Nice3point.Revit.Extensions`.
- [ ] `RevitUtils/Helpers/UnitManager.cs`: evaluate replacing `UnitUtils.*` with `ToMillimeters()` / `ToFeet()` while accounting for the pre-2021 API.
- [ ] `ExportModule/Processors/*.cs`: remove remaining direct bypasses around `RevitUtils` when the scenario already has a helper.
- [ ] Document exceptions where direct Revit API usage is simpler and safer with a `WHY` comment.

**Done when:** new Revit API scenarios are added through `RevitUtils` instead of copying collector/parameter/transaction boilerplate into feature modules.

### Observability

- [ ] Add an OpenTelemetry adapter for `CommonUtils.Logging` in headless scenarios.
- [ ] Add per-sheet metrics for DWG/PDF: sheet number, duration, result, path.
- [ ] Propagate export metrics to `ResultFile` or a sidecar file if TelegramBot needs to show progress/statistics.
- [ ] Add correlation id from `TaskFile.commandId` to WorkerBridge logging scope.

**Done when:** the production worker can be diagnosed from logs/metrics without access to the Revit UI.

---

## After v1.0

### New Modules

- [ ] `ParameterModule` — bulk editing of element parameters.
- [ ] `SheetModule` — automatic sheet and view generation from a template.
- [ ] `LinkModule` — linked-file management: load, reload, status.

### WorkerBridge

- [ ] Support `IFC`, `BIMDOC`, and `CLASHREP` commands.
- [ ] Support `AUTORES` through an external Python script that follows the contract.
- [ ] Type `TaskFile.options` by `commandText`.
- [ ] Configure custom `BaseExportDirectory` for WorkerBridge without breaking the contract.
- [ ] Consider REST/WebSocket transport instead of the file contract if Worker moves to an API.

### Infrastructure

- [ ] Codebase diagram: Mermaid in `Docs/Architecture.md` or an interactive map through `gitnexus wiki`.
- [ ] NuGet packages for `CommonUtils` / `RevitUtils` if external consumers appear.
- [ ] Installer/MSIX for deployment without manual `.addin` copying.
- [ ] Second analyzer wave: performance rules (`CA18xx`) and targeted suppressions with `WHY`.

---

## Versioning

The project follows [Semantic Versioning](https://semver.org/).

| Version | Planned Scope |
|---------|---------------|
| `v0.9` | WorkerBridge contract sync, security validation, process docs |
| `v1.0` | Stable JSON contract, production-ready WorkerBridge, closed High/Critical risks |
| `v1.x` | New feature modules, installer, extended metrics, additional transports |

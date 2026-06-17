# Recommendations

Strategic recommendations for the current pre-`v1.0` state of RevitBIMFusion.

## 1. Priority Summary

| Priority | Recommendation | Reason |
|----------|----------------|--------|
| 1 | Synchronize the WorkerBridge contract with TelegramBot | DTO/schema/retry mismatches cause timeouts and false retries |
| 2 | Strengthen input validation | `TaskFile`, paths, and `.rvt` files come from outside the add-in and must be treated as untrusted |
| 3 | Formalize the PR/issue process | Before `v1.0`, checks, templates, and ownership need to be reproducible |
| 4 | Continue `RevitUtils` modernization | Manual Revit API boilerplate should move toward `Nice3point.Revit.Extensions` |
| 5 | Add observability for headless WorkerBridge | Without UI access, diagnostics must rely on structured logs, correlation ids, and metrics |

## 2. Architecture Recommendations

### 2.1 Keep Revit API Boilerplate in RevitUtils

`ExportModule`, the host, and future feature modules should not duplicate low-level `FilteredElementCollector`, `LookupParameter`, `UnitUtils.*`, or `Transaction` patterns. If a scenario repeats or is needed outside one class, add a helper to `RevitUtils`.

Inside `RevitUtils`, first check `Nice3point.Revit.Extensions`. If it already provides a safe API such as `FindParameter`, `ToElement<T>`, `CollectElements()`, or `ToMillimeters()`, use that API instead of writing manual wrappers.

### 2.2 Keep WorkerBridge Options Whitelisted

`TaskFile.options` must remain a whitelist contract, not a free-form configuration surface for the whole add-in. Currently supported keys are `continueOnError` and `openFolder`; PDF-related keys are logged as follow-up. Before adding keys, update:

- `Docs/BimPluginContract.md`
- `WorkerBridge/AGENTS.md`
- `ROADMAP.md` if the change creates follow-up work

### 2.3 Keep WorkerBridge Server-Safe

WorkerBridge must be safe for server execution:

- `openFolder` defaults to `false`
- errors return through `ResultFile`, not UI dialogs
- long operations provide progress or diagnostics
- logs include `commandId` / correlation context when available

### 2.4 Use Per-Execution Context for Deep Private Call Chains

When a processor or command initializes values once in an entry point and then passes them through several private helpers, consider storing those values in private per-execution fields.

Use this pattern when:

- the value is initialized once at the command entry point
- the value is read by two or more private helpers in the same class
- the class lifetime matches one command execution

Do not use this pattern when:

- the value changes between items, sheets, or groups
- the context crosses class or module boundaries
- the service is singleton or otherwise long-lived
- the value is used only in one method

Additional rules:

- initialize all fields in one block at the start of `Execute`/`ExportCore`
- use `= null!;` for nullable reference types when assignment is guaranteed before use
- do not make per-execution state `static`
- keep DI services such as `logger`, `config`, and `*Service` as constructor dependencies

## 3. Process Recommendations

- Before PR review, build `Debug.R19`, `Debug.R23`, and `Debug.R26`.
- For WorkerBridge changes, verify JSON Schema and `Docs/BimPluginContract.md`.
- Update user-facing documentation when behavior changes.
- When closing roadmap work, remove it from `ROADMAP.md` instead of leaving checked-off backlog items.
- Treat explicitly dated audit documents as historical snapshots.

## 4. Risks Before v1.0

| Risk | Severity | Tracking |
|------|----------|----------|
| TelegramBot and AddIn diverge on DTO/schema | High | `ROADMAP.md` -> WorkerBridge contract sync |
| Untrusted `TaskFile` can point to unexpected paths | High | `ROADMAP.md` -> Security & input validation |
| Installation documentation is missing | Medium | `ROADMAP.md` -> Process quality |
| Manual Revit API boilerplate keeps growing | Medium | `ROADMAP.md` -> RevitUtils modernization |
| Headless diagnostics are insufficient | Low | `ROADMAP.md` -> Observability |

## 5. Recommended PR Order

1. WorkerBridge schema/DTO sync with TelegramBot.
2. Security validation for task/result paths and TaskFile size.
3. Installation and PR process documentation.
4. Small PRs by one helper file in `RevitUtils`.
5. Correlation id and per-sheet metrics for WorkerBridge/export logs.

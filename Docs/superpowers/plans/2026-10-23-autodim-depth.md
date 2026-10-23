# AutoDIM: deepen preparation, evaluation and verification

Baseline: e49c017b. Implement all three candidates approved by the user on 2026-10-23.

## Global constraints
- Preserve dimension selection, ledger ownership, creation order, R0 and U/C/H/X/M semantics, candidate order, caches, calibration, room probes and transaction ownership.
- Preserve current English logging behavior, including the latest noise reductions. No DI/MVVM, dependencies, speculative interfaces, threshold changes or broad ledger rewrite. ADR-0001 stands.
- Pure logic tests belong in AutoDimensionModule.Tests (net8.0, Compile Include). No new Revit test framework or growing fake Document.
- Consult GitNexus impact before editing existing symbols; report HIGH/CRITICAL and verify UNKNOWN/incorrect graph edges against actual call sites.
- Do not commit or push. The parent owns architecture documentation; implementer owns code and focused tests.

## Task 1: Implement the three connected architecture changes

### Ownership and sequence
1. Text layout preparation: extract shared contextual label preparation from DimensionTextLayoutSession.BuildLabels and its room-rule helpers into a cohesive pure module under Services/TextLayout. Reuse RoomPointIndex and LabelRoomAlongProbe. Actual dimension snapshots and forecast facts must call the same preparation. Keep document reads, metrics collection, room verification, logging and Revit handles in the session adapter. Preserve room sampling/cost accounting and the distinction between no rooms and labels outside rooms. Name types after Text layout; do not add glossary concepts unnecessarily.
2. Plan evaluation: make the existing complete Simulator evaluation testable over prepared data without Document, DimensionType or a live DimensionTextLayoutSession. Move evaluation, retained-reference ordering, label cache and baseline coverage together into a pure module; retain axis collection, candidate geometry and final DimLine shifts in DimensionPlan. Reuse ReferenceLedger, PlanCoverage and LabelBatchLayout. Do not merely move Simulator and leave its live-session dependency behind. Do not change the search or budget rules.
3. Forecast/fact verification: consolidate selection of comparisons and regression verdicts currently in PlanDimensionCoordinator into a pure coherent module. Coordinator captures phases and emits the report; geometry predicates stay in LabelGeometry. Preserve separate checks after NewDimension and after Apply, existing message content/severity, diagnostics limits, partial/unread and cancelled-Apply behavior. Returning structured comparison diagnostics plus verdicts is sufficient; avoid a pass-through method per existing comparison.

### Test-first acceptance
- Add focused tests first and show a meaningful RED (missing pure module surface is acceptable for this refactor), then GREEN.
- Shared preparation: own room, nearest room along the line, no placed rooms versus outside existing rooms, and agreement of contextual preparation for equivalent actual/forecast segment data. Keep existing calibration tests.
- Integrated evaluation: ownership change affects retained witnesses and labels; baseline R0 preservation is checked for each measure; conflicts/coverage are evaluated together with deterministic rank/label ordering. Existing PlanSearch and ledger tests must stay intact.
- Integrated verification: a missing R0 pair, changed label count, input/placement discrepancy, distinct pre/post Apply verdicts, cancelled Apply and unread positions. Existing LabelGeometryTests stay meaningful.
- Pure modules are linked via Compile Include; add no broad Revit stubs. Prefer internal immutable facts and simple functions/delegates already used in this codebase.

### Verification
- Focused tests while iterating, full `dotnet test AutoDimensionModule.Tests` once after changes.
- Parent runs `dotnet build AutoDimensionModule/AutoDimensionModule.csproj -c Debug.R23 -warnaserror`, with deployment disabled if applicable.
- Parent reviews diff, docs, and graph changes. No Revit launch or deploy is required.

### Report
Write detailed implementation report outside the repo at C:/Users/y.zhumabayev/AppData/Local/Temp/autodim-architecture-task-1-report.md, including RED/GREEN commands and results, changed files, decisions and remaining concerns. Return status and short test result only. Do not spawn subagents.

## Review focus
- Revit callbacks or retained session references leaking into pure evaluation.
- Changes in ordering, visibility, room-cache lifetime, baseline pairs or label geometry.
- A comparison module that merely relocates calls while leaving verdict composition in the coordinator.
- Cancelled Apply and unread positions retain their current semantics.

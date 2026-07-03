# Full Codebase Audit and Refactoring Design

**Goal:** Audit the complete RevitBIMFusion repository, remove proven waste and duplication, improve confirmed algorithmic weak points, preserve behavior across Revit 2019/2023/2026, and make all documentation describe only the resulting code.

## Scope and constraints

- Audit every production project, both executable check projects, repository guidance, user documentation, and historical files under `Docs/superpowers`.
- Preserve the existing dependency tiers:
  - `CommonUtils`: Revit-independent utilities.
  - `RevitUtils`: stable cross-version Revit API helpers.
  - `ExportModule`: export domain and infrastructure.
  - `WorkerBridge`: worker contract and orchestration.
  - `RevitBIMFusion`: composition root and host integration.
- Do not introduce another generic `utils` project or folder. The repository already has the two required utility layers.
- Do not delete or incompatibly rename public `RevitUtils` helpers; its module contract requires backward compatibility.
- Keep all code compatible with `net47`, `net48`, and `net8.0-windows7.0`.
- Apply GitNexus impact analysis before editing every affected symbol. Stop and warn before HIGH or CRITICAL changes.

## Audit method

1. Map startup, worker, PDF, DWG, NWC, and DATA execution flows through GitNexus.
2. Inspect algorithms for repeated traversal, avoidable materialization, unbounded work, unnecessary waits, and high-allocation hot paths.
3. Find unused types and members by combining graph references, compiler evidence, and repository-wide text search. Text search alone is not sufficient for reflection-facing Revit types.
4. Find wrappers and single-implementation abstractions, retaining only external contracts, cross-project seams, and Revit compatibility shims.
5. Compare code, checks, current documentation, and historical plans/specs for stale names or behavior.

## Refactoring waves

### 1. Correctness and executable checks

- Repair the currently broken `CommonUtils.Checks` project and expand it only with small regression checks needed by changed non-Revit logic.
- Remove the unconditional final `Thread.Sleep` performed before a successful `FileValidator.VerifyFileWithRetry` return while preserving its bounded retry behavior.
- Resolve actionable nullable warnings without hiding them through suppression.

### 2. Algorithmic simplification

- Replace fuzzy Levenshtein matching for the fixed NWC export view name with exact ordinal case-insensitive matching. This removes accidental reuse of unrelated views and the only need for the Levenshtein implementation.
- Stream DATA aggregation where possible instead of retaining separate complete element and summary lists.
- Optimize other paths only when the audit demonstrates a measurable complexity, allocation, or blocking-I/O improvement. Do not replace readable LINQ outside a demonstrated hot path.

### 3. Architecture and DRY

- Keep business operations in their owning module.
- Move only genuinely Revit-independent shared mechanics into `CommonUtils`; keep Revit API mechanics in `RevitUtils`.
- Remove the always-true `WorkerAvailability` indirection and unused members such as `FileCleaner.CleanupFiles` only after impact analysis confirms no reflection or external contract.
- Inline wrappers only when they add no validation, translation, logging, orchestration, compatibility, or contract value.

### 4. Documentation

- Update `AGENTS.md`, `CLAUDE.md`, module guides, architecture, contract, user guide, comments, and XML documentation.
- Remove stale references to `SectionColorResolver`, `ExplorerService`, SQLite DATA output, removed ribbon flows, obsolete signatures, and other superseded behavior found during the audit.
- Update or delete historical `Docs/superpowers` plans/specs that describe behavior no longer present. No historical exception is retained.
- Keep one authoritative description for each current behavior and link to it instead of duplicating details.

## Runtime and error behavior

- Export success remains binary: incomplete output is a failure.
- Existing bounded waits, atomic-result intent, cleanup safety, structured logging, and headless execution behavior remain unless a regression check proves a safer replacement.
- Expected environmental failures continue to produce actionable results or warnings; fatal runtime failures are not swallowed.
- No new dependencies or speculative abstractions are introduced.

## Verification

For every behavioral refactoring:

1. Add or update a minimal check and observe the expected failure first.
2. Apply the smallest production change.
3. Run the focused check to green.

Final verification:

- `dotnet format --verify-no-changes`
- `dotnet run --project CommonUtils.Checks -c Debug.R19`, `Debug.R23`, and `Debug.R26`
- `dotnet run --project ExportModule.Checks -c Debug.R19`, `Debug.R23`, and `Debug.R26`
- `dotnet build -c Debug.R19`
- `dotnet build -c Debug.R23`
- `dotnet build -c Debug.R26`
- repository-wide stale-reference scan
- GitNexus `detect_changes({scope: "compare", base_ref: "master"})`

## Deliverables

- Prioritized algorithm and performance findings with evidence and alternatives.
- Final folder tree and rationale for retained boundaries.
- Minimal reviewed code diff implementing confirmed improvements.
- Updated documentation with stale behavior removed.
- Verification results and any remaining risks that require a real Revit integration run.

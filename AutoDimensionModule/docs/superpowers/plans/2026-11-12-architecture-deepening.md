# AutoDIM Architecture Deepening Implementation Plan

> Execute locally, preserving the user's existing project changes. Spec: `C:\Users\y.zhumabayev\.codex\visualizations\2026\11\12\01a1cf4d-f938-72b0-88b2-32c6803a6139\autodim-deepening-design.md`.

**Goal:** Concentrate stage 13 and text-layout lifecycle invariants and verify optimized cross-room merge against exhaustive search.

**Architecture:** Keep the ledger's pure decision separate from Revit operations; bring the audit alongside its ledger result. Keep Revit transactions at the coordinator and centralize text lifecycle consistency inside existing layout logic. Preserve the exhaustive merge oracle.

**Tech Stack:** C# 14, Revit 2019–2026, xUnit net8.

## Constraints and review focus

- Preserve ADR 0001/0004, scores, tie rules, logging, transactions, rollback and deliberate short/Auxiliary drops.
- Verify split segments, lost representatives, failed and unread Apply, changed forecast inputs and permutation-sensitive merge results.
- Check GitNexus impact before editing each symbol. Do not change the existing modified project file.

## 1. Ledger outcome

- [x] Test retained-piece construction and preservation audit through a ledger outcome, including splits and lost measurements.
- [x] Implement the outcome by associating the existing audit with the ledger plan; keep deliberate post-plan drops out of the audited set.
- [x] Replace the caller's duplicate conversion/audit with the outcome and run ledger tests.

## 2. Text layout

- [x] Test reuse/capture and post-Apply outcome together through the existing pure layout seam, including mismatched references, unread positions and abort.
- [x] Place lifecycle decisions with their data in the layout module, keeping transaction timing and diagnostics unchanged.
- [x] Run focused layout tests.

## 3. Cross-merge correctness

- [x] Add deterministic optimized-versus-exhaustive tests varying inputs, ordering, normals and boundary scores.
- [x] Fix pruning only if the comparison exposes a divergence; preserve ordering and performance.
- [x] Run merge tests and full suite.

## Verification

- [x] Build Debug.R19, R23, R24, R25 and R26; run all tests.
- [ ] Revit diagnostic: blocked at an unsigned add-in security prompt before model processing. Architecture docs updated.

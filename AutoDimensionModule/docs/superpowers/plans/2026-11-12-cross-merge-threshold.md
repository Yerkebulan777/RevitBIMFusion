# Cross-merge threshold implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans or superpowers:subagent-driven-development. Steps use checkbox syntax.

**Goal:** Apply 1500/750 mm stage 12 limits and migrate the saved threshold once.

**Architecture:** Retain the existing configurable base and half-limit rule. Version the threshold in settings so legacy values are replaced once; preserve other settings and prevent changes to the WorkerBridge snapshot after its hash is calculated.

**Tech stack:** C#, Revit 2019–2026, .NET, xUnit, XML.

**Spec:** `AutoDimensionModule/docs/superpowers/specs/2026-11-12-cross-merge-threshold-design.md`.

**Ruling:** Apply migration on read and persist its version when Settings is saved. WorkerBridge explicitly promises that runs do not modify settings XML; until Settings is saved, legacy files remain on disk but consistently load with the new limit.

## Global constraints

- Stage 12 defaults: same direction or absent normal 1500 mm, opposing direction 750 mm; equality passes.
- After migration, a saved custom threshold survives and opposing normals use half of it.
- Preserve every other setting, existing error handling and snapshot/hash contract. Do not change other stages.
- Run GitNexus upstream impact before each symbol edit; the index was one commit behind during planning.

## Review focus

- Old XML with explicit custom or legacy threshold: migrate to 1500 without losing unrelated settings.
- Old XML with no threshold: use 1500; existing settings remain intact.
- New XML with custom threshold, including zero: round-trip without resetting it.
- WorkerBridge snapshot: the hashed snapshot and settings used by every view agree; no later mutation.
- A pair with either or both `NoShift` parents uses the full limit regardless of the stored vector direction.

### Task 1: Thresholds and settings migration

**Files:**

- Modify: `AutoDimensionModule/Core/DimensionThresholds.cs`, `Core/DimensionAlgorithmSettings.cs`, `Core/DimensionSettingsCatalog.cs`, and the relevant entry points in `Core/DimensionBatch.cs` and `Core/PlanDimensionCoordinator.cs` if needed to persist migration safely.
- Test: `AutoDimensionModule.Tests/WeightedCollinearMergeTests.cs`, `DimensionAlgorithmSettingsTests.cs`.
- Update: `Docs/AutoDimension-Rooms.md` and other descriptions of the stage 12 default.

**Interfaces:** `DimensionAlgorithmSettings.Load(string)` returns settings; `TrySave(string)` persists them. `RoomLineMerger.MergeAcrossRooms` uses `DimensionThresholds.MergeMaxPerpMm`; `DimLine.HasOpposingShift(DimLine)` excludes `NoShift`.

- [ ] Add failing tests for 1500/1501 mm same direction and 750/751 mm opposing, including each `NoShift` parent and both parents, and for a custom base value.
- [ ] Add failing tests for legacy XML with an explicit threshold, legacy threshold names, omitted threshold and unrelated settings; assert effective 1500 and preservation of other settings. Save and reload a new custom threshold, including zero, and assert it survives.
- [ ] Add checks for an old WorkerBridge snapshot: its recorded hash must match the bytes used for all view runs, and loading it must not modify it after hashing. Check missing, invalid and read-only settings preserve existing failure behavior.
- [ ] Run `dotnet test AutoDimensionModule.Tests` from the repository root and confirm the new cases fail for the intended reason.
- [ ] Set the base default to 1500, add a threshold-version marker, and migrate old settings once while preserving unrelated XML/settings. Ensure a new or migrated file retains later user changes. Coordinate snapshot creation and persistence without mutating the snapshot after hashing.
- [ ] Update the Settings description and stage 12 documentation; retain the existing missing-normal rule.
- [ ] Run `dotnet test AutoDimensionModule.Tests` and build `Debug.R19`, `Debug.R23`, `Debug.R24`, `Debug.R25`, and `Debug.R26`; report any unavailable prerequisites.
- [ ] Review the diff and run GitNexus `detect_changes(scope: all)` before any commit.

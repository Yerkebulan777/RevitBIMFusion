# Wall Profile Trim in Auto-Fix Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Auto-fix trims the edges of a wall profile where geometry join cannot remove a clash with a wall or floor.

**Architecture:** Selection and accept/reject rules go to `Core`. A new `Revit/ClashWallProfileTask.cs` trims one wall inside a `TransactionGroup` and rolls it back unless the clash is gone. `ClashOpeningTask.ExecuteAutoFix` tries join first, then the trim.

**Tech Stack:** C# 14, Revit API (`Wall.CreateProfileSketch`, `SketchEditScope`, `GeometryCreationUtilities`, `BooleanOperationsUtils`), xUnit.

**Spec:** [2026-12-23-wall-profile-autofix-design.md](../specs/2026-12-23-wall-profile-autofix-design.md)

## Global Constraints

- Only a local basic wall of group «Авто» is edited. Floors and the cutting wall never change.
- Outer contour only: no new inner loops, existing inner loops untouched. No openings, no offsets, no new button.
- Gap between wall and construction: 0.
- Sketch code is under `#if !REVIT2019`; Debug.R19 must still build.
- Counter label «профиль изменён». Russian texts follow the surrounding code.
- Before editing a symbol run GitNexus `impact`; before each commit run `detect_changes` ([AGENTS.md](../../../AGENTS.md)). Commit to `master`.
- Build: `npm run typecheck`. Tests: `dotnet test ClashWorksModule.Tests`.

## Review Focus

Revit decides these; no unit test reaches them, so Task 4 checks each by hand.

- Wall with top or base attached: trimmed correctly, or rolled back with a reason.
- Wall joined at corners: the joins survive the edit, or the step rolls back.
- One wall in two report rows: the second trim edits the existing sketch and keeps the first.
- Wall in a group or owned by another user: «Вручную», model unchanged, the run continues.
- Linked floor placed twice: status «Исправлено» only when no instance intersects.

---

### Task 1: Spike — rollback of a sketch edit (gate)

**Files:** temporary edit of `ClashWorksModule/Revit/ClashWallJoinTask.cs`, never committed. Modify the spec with the result.

- [ ] **Step 1: Insert at the start of `Execute`** (this runs in the real `ExternalEvent` context):

```csharp
using (var group = new TransactionGroup(document, "spike"))
{
    group.Start();
    if (first.SketchId == ElementId.InvalidElementId)
    {
        using var create = new Transaction(document, "spike create");
        create.Start();
        first.CreateProfileSketch();
        create.Commit();
    }
    using (var scope = new SketchEditScope(document, "spike edit"))
    {
        scope.Start(first.SketchId);
        using var edit = new Transaction(document, "spike move");
        edit.Start();
        var sketch = (Sketch)document.GetElement(first.SketchId);
        ElementTransformUtils.MoveElements(document,
            sketch.GetAllElements().Where(id => document.GetElement(id) is ModelCurve).ToList(), XYZ.BasisZ);
        edit.Commit();
        scope.Commit(new SpikeFailures());
    }
    _logger.LogInformation("spike: rollback={Status}, sketch={Sketch}", group.RollBack(), first.SketchId);
}
return new ClashAutoFixExecutionResult(ClashAutoFixOutcome.Skipped, "spike");
```

`SpikeFailures : IFailuresPreprocessor` returns `FailureProcessingResult.Continue`.

- [ ] **Step 2: In Revit 2023**, run auto-fix on one wall pair whose walls have corner joins. Expected: log `rollback=RolledBack`, the wall is where it was, no sketch remains, corner joins intact, Undo history unchanged.
- [ ] **Step 2b: Success path and refusal.** Run again with `group.Assimilate()` and an edit that deletes one sketch line, redraws it with `NewModelCurve` and resizes a neighbour with `SetGeometryCurve(curve, true)`. Expected: exactly one Undo entry, and Undo restores a wall with no sketch. Run once with `SpikeFailures` returning `ProceedWithRollBack`: the wall is unchanged and the group can still roll back.
- [ ] **Step 3: Write the observed result** into the spec section «Что проверить первым», then `git checkout -- ClashWorksModule/Revit/ClashWallJoinTask.cs`.
- [ ] **Gate:** if `Start` throws or rollback leaves changes, stop and take the result back to the user. Tasks 2–4 assume `TransactionGroup` works.

### Task 2: One pair model for walls and floors

**Files:**

- Modify: `Core/ClashIssue.cs`, `Core/ClashWallGroups.cs`, `Core/ClashAutoFix.cs`, `Core/ClashWallJoinRules.cs`, `Ui/ClashReviewViewModel.cs`, `Revit/ClashWallJoinTask.cs` (message), `Docs/ClashWorks.md` (column and pair list)
- Test: `ClashWorksModule.Tests/ClashAutoFixTests.cs`, `ClashWallGroupsTests.cs`

**Interfaces:** rename with GitNexus `rename`; do not add parallel properties.

- `ClashIssue`: new `ClashHostKind SecondHostKind`; `SecondWallPrefix` → `SecondHostPrefix`, `SecondWallGroup` → `SecondHostGroup`, `IsWallPair` → `IsHostPair => SecondHostKind != ClashHostKind.None`.
- `ClashWallScanSnapshot.FindWallPair` → `FindHostPair(...) : (ClashHostKind Kind, string Prefix)?`, the second host of a local wall+wall or wall+floor clash. `FindHost` prefers the wall in either element order. `CountClash` takes that second host and adds its row under its own kind.
- `ClashWallJoinRules.PairGroup(first, second, ClashHostKind secondKind)`: for a floor, `floor == Skip ? Skip : wall`; for walls unchanged.
- `WallPairCount` → `HostPairCount`; `ClashAutoFixOutcome.ProfileEdited`; `int ClashAutoFixSummary.ProfileEdited` (counts in `HasModelChanges`).

- [ ] **Step 1: Write the failing tests.**

```csharp
[Theory]
[InlineData((int)ClashWallGroup.Cut, (int)ClashWallGroup.Manual, (int)ClashWallGroup.Cut)]
[InlineData((int)ClashWallGroup.Cut, (int)ClashWallGroup.Skip, (int)ClashWallGroup.Skip)]
[InlineData((int)ClashWallGroup.Manual, (int)ClashWallGroup.Cut, (int)ClashWallGroup.Manual)]
[InlineData((int)ClashWallGroup.Skip, (int)ClashWallGroup.Cut, (int)ClashWallGroup.Skip)]
public void FloorPairFollowsWallGroup(int wall, int floor, int expected) =>
    Assert.Equal((ClashWallGroup)expected,
        ClashWallJoinRules.PairGroup((ClashWallGroup)wall, (ClashWallGroup)floor, ClashHostKind.Floor));

[Fact]
public void SummaryCountsEditedProfiles()
{
    var summary = new ClashAutoFixSummary(1);
    summary.Record(new ClashAutoFixStepResult(MakeIssue("A", 1), ClashAutoFixOutcome.ProfileEdited, ""));

    Assert.True(summary.HasModelChanges);
    Assert.Contains("профиль изменён: 1", summary.FormatSummary());
}
```

In `ClashWallGroupsTests`: wall `СЖМ-1` + floor `ПМ-2` in both orders give host `Wall/СЖМ` and pair `(Floor, "ПМ")`; two floors or a linked floor give no pair. Existing tests follow the renames and new texts: confirmation `Из них пар конструкций: 1`, summary label `геометрия объединена`.

- [ ] **Step 2: Run** the tests. Expected: compile errors for the new members.
- [ ] **Step 3: Implement.** Also: join message «Геометрия объединена.»; the confirmation sentence about resolved status names «отверстия, объединение и подрезку».
- [ ] **Step 4: Run** the tests. Expected: PASS.
- [ ] **Step 5: Commit** `feat(clashworks): select wall-floor pairs for auto-fix`.

### Task 3: Trim one wall

**Files:**

- Create: `Revit/ClashWallProfileTask.cs`
- Modify: `Core/ClashWallJoinRules.cs` (already linked into the tests), `Revit/ClashWallJoinTask.cs` (extract the overlap), `Revit/ClashOpeningTransaction.cs` (make `RollBackTaskFailures` internal)
- Test: `ClashWorksModule.Tests/ClashAutoFixTests.cs`

**Interfaces:**

- Produces: `static bool ClashWallJoinRules.IsPrism(double volume, double frontArea, double backArea, double shift, double wallWidth)`: `shift` is the in-plane distance between the two face centroids.
- Produces: `static bool ClashWallJoinRules.IsEdgeTrim(int solids, int loopsBefore, int loopsAfter)`.
- Produces: `static List<Solid>? Overlap(ExtractedElementGeometry a, ExtractedElementGeometry b)` in `ClashWallJoinTask`, taken out of `Measure`, which calls it. Null when either side has no solids, has meshes, or the boolean fails.
- Produces: `static ClashAutoFixExecutionResult ClashWallProfileTask.Execute(Document document, Wall wall, ClashOpeningElement cutter, ClashWallGroupSettings? settings, string clash)`. In `REVIT2019` it returns `Skipped`, so callers carry no `#if`.

- [ ] **Step 1: Write the failing tests.**

```csharp
[Theory]
[InlineData(2.0, 4.0, 4.0, 0.0, true)]   // prism through the whole wall
[InlineData(1.2, 4.0, 4.0, 0.0, false)]  // part of the thickness
[InlineData(2.0, 4.0, 0.0, 0.0, false)]  // does not reach the far face
[InlineData(2.0, 4.0, 4.0, 0.2, false)]  // crosses at an angle
[InlineData(0.0, 0.0, 0.0, 0.0, false)]
public void OverlapMustBeAStraightPrism(double volume, double front, double back, double shift, bool expected) =>
    Assert.Equal(expected, ClashWallJoinRules.IsPrism(volume, front, back, shift, 0.5));

[Theory]
[InlineData(1, 1, 1, true)]
[InlineData(1, 2, 2, true)]
[InlineData(1, 1, 2, false)]  // would make a hole
[InlineData(1, 2, 1, false)]  // would open an existing hole
[InlineData(2, 1, 2, false)]  // splits the wall
[InlineData(0, 1, 0, false)]  // removes the wall
public void OnlyTheOuterContourMayChange(int solids, int before, int after, bool expected) =>
    Assert.Equal(expected, ClashWallJoinRules.IsEdgeTrim(solids, before, after));
```

Tolerances: 1 % for volumes and areas, `Application.ShortCurveTolerance` for `shift`.

- [ ] **Step 2: Run** the tests. Expected: compile errors.
- [ ] **Step 3: Implement the rules and `Overlap`.** Run the tests. Expected: PASS.
- [ ] **Step 4: Implement `Execute`** in this order. Every rejection is `Skipped` with a Russian reason.
  1. Reject: group not «Авто», stacked member, `GroupId` set, location curve not a `Line`, `SketchId` invalid and `!CanHaveProfileSketch()`, cutter is a wall parallel to this one.
  2. `Overlap` of the wall with the cutter (`ExtractElementSolidsAndMeshes(cutter.Element, cutter.ToProject)`). Null: reject. Volume at most `ClashOpeningGeometry.MinimumIntersectionVolume`: `AlreadyCurrent`.
  3. `SolidUtils.SplitVolumes`; each piece must pass `IsPrism` with its faces normal to `wall.Orientation`.
  4. Reject if the bounding box of any `wall.FindInserts(true, true, true, true)` element, or of any `FamilyInstance` whose `Host` is this wall, intersects the overlap.
  5. Own `TransactionGroup` «Подрезка профиля стены» (not `TransactionHelper.TryTransactionGroup`: it drops the rollback status). If there is no sketch, `CreateProfileSketch` through `ClashOpeningTransaction.RunTransaction(..., rollBackCutFailures: true)`.
  6. Reject if the sketch plane normal is not horizontal (slanted wall).
  7. New contour: extrude `sketch.Profile` loops 1 ft along the plane normal; extrude each front face, moved onto the sketch plane, the same way; `Difference`; loops of the face facing the normal, moved back 1 ft. Reject unless `IsEdgeTrim` and every inner loop of the old profile is unchanged (same curve ends and midpoints). Merge collinear adjoining segments.
  8. `SketchEditScope.Start`; in one `RunTransaction`: keep each `ModelCurve` that matches a new curve, `SetGeometryCurve(curve, true)` on one that only got shorter or longer along its line, delete the rest, `NewModelCurve` the missing ones. `scope.Commit` with `RollBackTaskFailures { AnyCutFailure = true }`.
  9. Measure again. Roll back if the overlap is null or above the minimum, or the lost wall volume differs from the overlap volume by more than 1 % of the overlap. Else `Assimilate`, check `Committed`, return `ProfileEdited`, «Профиль стены изменён.», `wall.Id`.
  - Any `ApplicationException` or `ClashOpeningException` (short curves included): `scope.Cancel()` if active.
  - Every exit after step 5 that is not `ProfileEdited` rolls the group back. A status other than `RolledBack` returns `Failed` with `Abort: true`.
- [ ] **Step 5: Run** `npm run typecheck`. Expected: 0 warnings, 0 errors.
- [ ] **Step 6: Commit** `feat(clashworks): trim wall profile under a clash`.

### Task 4: Route auto-fix to join, then trim

**Files:**

- Modify: `Revit/ClashWallJoinTask.cs`, `Revit/ClashOpeningTask.cs` (`ClashAutoFixExecutionResult`, `ExecuteAutoFix`), `Revit/ClashFocusHandler.cs` (`HandleAutoFixStep`)
- Modify: `Docs/ClashWorks.md` (rule 8), `ClashWorksModule/AGENTS.md`, the spec status (and drop its «Revit 2019» line: ClashWorks has no UI there)

**Interfaces:**

- `ClashWallJoinTask.Execute(Document, ClashOpeningElement first, ClashOpeningElement second, ClashWallGroupSettings?, string clash)`: the single entry for a local basic wall against a wall or floor. It calls the trim itself; the result carries no signal field for it.
- `ClashAutoFixExecutionResult` gains `bool RequiresClearCheck = false` (set for every `Joined`, `ProfileEdited` and `AlreadyCurrent` from the wall path) and `bool Abort = false` (maps to `ClashAutoFixStepResult.Aborted`).

- [ ] **Step 1: One branch in `ExecuteAutoFix`** replaces the current wall-pair branch: a local basic wall and another wall or floor, local or linked, in either order.
- [ ] **Step 2: Inside the join task.**

| Pair                                    | Action                                                                             |
| --------------------------------------- | ---------------------------------------------------------------------------------- |
| two local basic walls                   | join (who cuts: `FirstCuts`); trim the cut wall on refusal                         |
| local basic wall + local floor          | join, the floor cuts, allowed by `CanJoin(floorGroup, wallGroup)`; trim on refusal |
| local basic wall + linked wall or floor | trim                                                                               |

«Refusal» means only: the intersection remained, or Revit rejected the join. Groups, duplicate and stacked wall stay `Skipped`. One join-and-verify method serves both local rows; `Classify` takes an `Element` and a host kind; no duplicate check for a floor. If the trim also skips, the message holds both reasons.

- [ ] **Step 3: Status check.** In `HandleAutoFixStep`, run the `CheckNoIntersection` loop (row and `Inner`, every link instance) when the mode is «Отверстие» **or** `RequiresClearCheck`; add `ProfileEdited` to the `canMarkResolved` outcomes.
- [ ] **Step 4: Run** `npm run typecheck`, `npm test`, and `dotnet build RevitBIMFusion.sln -c Debug.R19 -warnaserror -p:LaunchRevit=false -p:DeployAddin=false -p:DeployRevitAddin=false`. Expected: all pass.
- [ ] **Step 5: Check in Revit 2023**, each case followed by Undo: floor above the wall; wall-beam at the top edge; slanted contour; thinner wall ending inside a thicker one (trimmed); linked floor; wall with a door at the cut; second run («уже актуально»); the five Review Focus lines; and as «Вручную»: overlap in the middle of the contour, crossing at an angle, linked duplicate wall, a non-cutting face family at the cut.
- [ ] **Step 6: Update the docs and commit** `feat(clashworks): trim wall profiles in auto-fix`.

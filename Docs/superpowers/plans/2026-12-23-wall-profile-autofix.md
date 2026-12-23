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
- [ ] **Step 3: Write the observed result** into the spec section «Что проверить первым», then `git checkout -- ClashWorksModule/Revit/ClashWallJoinTask.cs`.
- [ ] **Gate:** if `Start` throws or rollback leaves changes, stop and take the result back to the user. Tasks 2–4 assume `TransactionGroup` works.

### Task 2: Select wall–floor pairs and count the trim

**Files:**

- Modify: `Core/ClashIssue.cs`, `Core/ClashWallGroups.cs`, `Core/ClashAutoFix.cs`, `Core/ClashWallJoinRules.cs`, `Ui/ClashReviewViewModel.cs` (the two places that set `SecondWallGroup`)
- Test: `ClashWorksModule.Tests/ClashAutoFixTests.cs`, `ClashWallGroupsTests.cs`

**Interfaces:**

- Produces: `(ClashWallGroup Wall, ClashWallGroup Floor)? ClashIssue.WallFloorGroups`. The «Группа» column and filter keep using `WallGroup`.
- Produces: `ClashWallScanSnapshot.FindWallFloorPair(issue, projectKey, hostById) : (string Wall, string Floor)?`, either element order, both local.
- Produces: `static ClashWallGroup ClashWallJoinRules.FloorPairGroup(ClashWallGroup wall, ClashWallGroup floor)`.
- Produces: `int ClashAutoFixPlan.WallFloorPairCount`, `ClashAutoFixOutcome.ProfileEdited`, `int ClashAutoFixSummary.ProfileEdited` (counts in `HasModelChanges`).

- [ ] **Step 1: Write the failing tests.**

```csharp
[Theory]
[InlineData((int)ClashWallGroup.Cut, (int)ClashWallGroup.Manual, (int)ClashWallGroup.Cut)]
[InlineData((int)ClashWallGroup.Cut, (int)ClashWallGroup.Skip, (int)ClashWallGroup.Skip)]
[InlineData((int)ClashWallGroup.Manual, (int)ClashWallGroup.Cut, (int)ClashWallGroup.Manual)]
[InlineData((int)ClashWallGroup.Skip, (int)ClashWallGroup.Cut, (int)ClashWallGroup.Skip)]
public void FloorPairFollowsWallGroup(int wall, int floor, int expected) =>
    Assert.Equal((ClashWallGroup)expected,
        ClashWallJoinRules.FloorPairGroup((ClashWallGroup)wall, (ClashWallGroup)floor));

[Fact]
public void SummaryCountsEditedProfiles()
{
    var summary = new ClashAutoFixSummary(1);
    summary.Record(new ClashAutoFixStepResult(MakeIssue("A", 1), ClashAutoFixOutcome.ProfileEdited, ""));

    Assert.True(summary.HasModelChanges);
    Assert.Contains("профиль изменён: 1", summary.FormatSummary());
}
```

In `ClashWallGroupsTests`, `FindWallFloorPairNeedsLocalWallAndFloor`: wall `СЖМ-1` + floor `ПМ-2` in both orders give `("СЖМ", "ПМ")`; two walls, two floors, a linked floor give `null`. In `ClashAutoFixTests`, a plan with one wall–floor pair (floor «Вручную», wall «Авто») has one candidate and the confirmation line `Из них пар стена–перекрытие: 1`.

- [ ] **Step 2: Run** the tests. Expected: compile errors for the new members.
- [ ] **Step 3: Implement.** `BuildPlan` takes `FloorPairGroup` when `WallFloorGroups` is set; wall–floor pairs sort with wall pairs, before openings.
- [ ] **Step 4: Run** the tests. Expected: PASS.
- [ ] **Step 5: Commit** `feat(clashworks): select wall-floor pairs for auto-fix`.

### Task 3: Trim one wall

**Files:**

- Create: `Core/ClashWallProfileRules.cs`, `Revit/ClashWallProfileTask.cs`
- Modify: `Revit/ClashOpeningTransaction.cs` (make `RollBackTaskFailures` internal), `ClashWorksModule.Tests.csproj` (link the rules file)
- Test: `ClashWorksModule.Tests/ClashWallProfileRulesTests.cs`

**Interfaces:**

- Produces: `static bool ClashWallProfileRules.IsFullThickness(double volume, double faceArea, double wallWidth)`.
- Produces: `static bool ClashWallProfileRules.IsEdgeTrim(int solids, int loopsBefore, int loopsAfter)`.
- Produces: `static ClashAutoFixExecutionResult ClashWallProfileTask.Execute(Document document, Wall wall, ClashOpeningElement cutter, ClashWallGroupSettings? settings, string clash)`.

- [ ] **Step 1: Write the failing tests.**

```csharp
[Theory]
[InlineData(2.0, 4.0, 0.5, true)]   // prism through the whole wall
[InlineData(1.2, 4.0, 0.5, false)]  // part of the thickness
[InlineData(2.4, 4.0, 0.5, false)]  // slanted across the thickness
[InlineData(2.0, 0.0, 0.5, false)]
public void OverlapMustBeAPrismThroughTheWall(double volume, double area, double width, bool expected) =>
    Assert.Equal(expected, ClashWallProfileRules.IsFullThickness(volume, area, width));

[Theory]
[InlineData(1, 1, 1, true)]
[InlineData(1, 2, 2, true)]
[InlineData(1, 1, 2, false)]  // would make a hole
[InlineData(1, 2, 1, false)]  // would open an existing hole
[InlineData(2, 1, 2, false)]  // splits the wall
[InlineData(0, 1, 0, false)]  // removes the wall
public void OnlyTheOuterContourMayChange(int solids, int before, int after, bool expected) =>
    Assert.Equal(expected, ClashWallProfileRules.IsEdgeTrim(solids, before, after));
```

Tolerance in `IsFullThickness`: `|volume - faceArea * wallWidth| <= 1 %` of volume.

- [ ] **Step 2: Run** the tests. Expected: compile errors.
- [ ] **Step 3: Implement the rules.** Run the tests. Expected: PASS.
- [ ] **Step 4: Implement `Execute`** in this order. Every rejection is `Skipped` with a Russian reason.
  1. Reject: group not «Авто», stacked member, location curve not a `Line`, `SketchId` invalid and `!CanHaveProfileSketch()`.
  2. Overlap = intersection of the wall solid with each cutter solid (`cutter.ToProject` applied). No volume: `AlreadyCurrent`.
  3. For each overlap take its planar face with normal `wall.Orientation`; reject unless `IsFullThickness`.
  4. Reject if the bounding box of any `wall.FindInserts(true, true, true, true)` element intersects the overlap.
  5. `TransactionGroup` «Подрезка профиля стены». If there is no sketch, `CreateProfileSketch` through `ClashOpeningTransaction.RunTransaction(..., rollBackCutFailures: true)`.
  6. Reject if the sketch plane normal is not horizontal (slanted wall).
  7. New contour: extrude `sketch.Profile` loops 1 ft along the plane normal; extrude each overlap face, moved onto the sketch plane, the same way; `Difference`; `SolidUtils.SplitVolumes`; the loops of the face facing the normal, moved back 1 ft. Reject unless `IsEdgeTrim`.
  8. `SketchEditScope.Start`; in one `RunTransaction`, keep every `ModelCurve` whose ends and midpoint match a new curve, delete the others, `NewModelCurve` the missing ones; `scope.Commit` with `RollBackTaskFailures { AnyCutFailure = true }`.
  9. Measure the common volume again. Above `ClashOpeningGeometry.MinimumIntersectionVolume`: `group.RollBack()`, else `group.Assimilate()` and return `ProfileEdited`, «Профиль стены изменён.», `wall.Id`.
  - Any `ApplicationException` or `ClashOpeningException` (short curves included): `scope.Cancel()` if active, `group.RollBack()`, `Skipped`.
- [ ] **Step 5: Run** `npm run typecheck`. Expected: 0 warnings, 0 errors.
- [ ] **Step 6: Commit** `feat(clashworks): trim wall profile under a clash`.

### Task 4: Route auto-fix to join, then trim

**Files:**

- Modify: `Revit/ClashWallJoinTask.cs`, `Revit/ClashOpeningTask.cs` (`ClashAutoFixExecutionResult`, `ExecuteAutoFix`), `Revit/ClashFocusHandler.cs` (`HandleAutoFixStep`: add `ProfileEdited` to the `canMarkResolved` outcomes)
- Modify: `Docs/ClashWorks.md` (rule 8 and the auto-fix pair list), `ClashWorksModule/AGENTS.md`, the spec status (and drop its «Revit 2019» line: ClashWorks has no UI there)

**Interfaces:**

- Consumes: `ClashWallProfileTask.Execute`, `ClashIssue.WallFloorGroups`.
- Produces: `ElementId? ClashAutoFixExecutionResult.ProfileTargetId = null`, set by the join task only when Revit refuses the join or the intersection remains.
- Produces: `static ClashAutoFixExecutionResult ClashWallJoinTask.Execute(Document, Wall wall, Floor floor, ClashWallGroupSettings?, string clash)`; the floor keeps the common volume, the wall must be «Авто» and the floor not «Пропустить».

- [ ] **Step 1: Add the floor overload.** `Measure` takes `Element`; no duplicate check for a floor.
- [ ] **Step 2: Route in `ExecuteAutoFix`**, before `IsOpeningPair`, in either element order:

| Pair                                    | Action                                                 |
| --------------------------------------- | ------------------------------------------------------ |
| local basic wall + local basic wall     | join; on `ProfileTargetId` trim that wall by the other |
| local basic wall + local floor          | join; on `ProfileTargetId` trim the wall               |
| local basic wall + linked wall or floor | trim                                                   |
| anything else                           | unchanged                                              |

If the trim also skips, the message holds both reasons. In `REVIT2019` the join result is returned as is.

- [ ] **Step 3: Run** `npm run typecheck`, `npm test`, and the R19 build `dotnet build RevitBIMFusion.sln -c Debug.R19 -warnaserror -p:LaunchRevit=false -p:DeployAddin=false -p:DeployRevitAddin=false`. Expected: all pass.
- [ ] **Step 4: Check in Revit 2023**, each case followed by Undo: floor above the wall; wall-beam at the top edge; slanted contour; linked floor; wall with a door at the cut; wall end inside another wall mid-face («Вручную»); second run («уже актуально»); and the five Review Focus lines.
- [ ] **Step 5: Update the docs and commit** `feat(clashworks): trim wall profiles in auto-fix`.

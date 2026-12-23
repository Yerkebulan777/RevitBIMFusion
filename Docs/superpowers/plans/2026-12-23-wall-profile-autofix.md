# Wall Trim in Auto-Fix Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Auto-fix trims a wall where geometry join cannot remove a clash with a wall or floor: by wall parameters first, by profile for the rest.

**Architecture:** Selection, shape and accept rules go to `Core/ClashWallJoinRules.cs`. `Revit/ClashWallTrimTask.cs` is the single trim entry: guards, overlap, then parameter fit; `Revit/ClashWallProfileTask.cs` takes what parameters cannot. `ClashWallJoinTask` tries join first.

**Tech Stack:** C# 14, Revit API (`WallUtils`, `LocationCurve`, `SketchEditScope`, `GeometryCreationUtilities`, `BooleanOperationsUtils`), xUnit.

**Spec:** [2026-12-23-wall-profile-autofix-design.md](../specs/2026-12-23-wall-profile-autofix-design.md)

Tasks 1–4 ship the limits and a working parameter fit and do not depend on the spike. Tasks 5–6 add the profile.

## Global Constraints

- Only a straight local basic wall of group «Авто» is edited. Floors and the cutting wall never change.
- Outer boundary only: no new inner loops, existing inner loops untouched. No `NewOpening`, no new button.
- Gap between wall and construction: 0.
- Trim depth at most `MaxTrimMm` (default 1000). User limits live in settings, not in constants.
- Sketch code is under `#if !REVIT2019`; Debug.R19 must still build.
- Counter label «стена подрезана». Russian texts follow the surrounding code.
- Every change is verified (clash gone, lost wall volume equals overlap volume within 1 % of the overlap) or rolled back.
- Before editing a symbol run GitNexus `impact`; before each commit run `detect_changes` ([AGENTS.md](../../../AGENTS.md)). Commit to `master`.
- Build: `npm run typecheck`. Tests: `dotnet test ClashWorksModule.Tests`.

## Review Focus

Revit decides these; no unit test reaches them, so Tasks 4 and 6 check them by hand.

- Wall joined at corners: the far join survives, or the step rolls back.
- One wall in two report rows (top, then end): the second trim keeps the first.
- Wall with inserts near the trimmed end: inserts do not move, or the step rolls back.
- Wall in a group or owned by another user: «Вручную», model unchanged, the run continues.
- Linked floor placed twice: status «Исправлено» only when no instance intersects.

---

### Task 1: All limits in settings

**Files:**

- Modify: `Core/ClashOpeningSettings.cs`, `Core/ClashOpeningSizing.cs` (drop the three limit constants), `Core/ClashWallJoinRules.cs`, `Revit/ClashOpeningTask.cs`, `Revit/ClashWallJoinTask.cs`, `Ui/ClashReviewViewModel.cs`, `Ui/ClashReviewWindow.xaml`, `Docs/ClashWorks.md`
- Test: `ClashWorksModule.Tests/ClashOpeningSizingTests.cs`, `ClashAutoFixTests.cs`

**Interfaces:**

- Produces on `ClashOpeningSettings`: `double MaxTrimMm = 1000`, `MaxClashDiagonalMm = 1500`, `MaxOpeningDiagonalMm = 3000`, `MaxCorrectionMm = 150`, `MinHostThicknessMm = 100`, `DuplicatePercent = 95`. Saved, loaded and sanitized like `MergeGapMm`; `DuplicatePercent` is clamped to 50–100.
- `ClashWallJoinRules.IsDuplicate(common, first, second, double percent)`.

- [ ] **Step 1: Write the failing test.**

```csharp
[Fact]
public void LimitsSurviveSaveAndLoad()
{
    string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.xml");
    try
    {
        Assert.Equal(1000, ClashOpeningSettings.Load(path).MaxTrimMm);
        new ClashOpeningSettings(MaxTrimMm: 700, DuplicatePercent: 10).Save(path);

        ClashOpeningSettings loaded = ClashOpeningSettings.Load(path);

        Assert.Equal((700d, 50d, 1500d), (loaded.MaxTrimMm, loaded.DuplicatePercent, loaded.MaxClashDiagonalMm));
    }
    finally
    {
        File.Delete(path);
    }
}
```

- [ ] **Step 2: Run** the tests. Expected: compile errors.
- [ ] **Step 3: Implement.** Replace each constant use with the setting, messages included. In the settings panel add a section «Ограничения» with these six fields and «Предел объединения», validated like the existing millimetre fields.
- [ ] **Step 4: Run** the tests and `npm run typecheck`. Expected: PASS, 0 warnings.
- [ ] **Step 5: Commit** `feat(clashworks): move limits to settings`.

### Task 2: One pair model for walls and floors

**Files:**

- Modify: `Core/ClashIssue.cs`, `Core/ClashWallGroups.cs`, `Core/ClashAutoFix.cs`, `Core/ClashWallJoinRules.cs`, `Ui/ClashReviewViewModel.cs`, `Revit/ClashWallJoinTask.cs` (message), `Docs/ClashWorks.md` (column and pair list)
- Test: `ClashWorksModule.Tests/ClashAutoFixTests.cs`, `ClashWallGroupsTests.cs`

**Interfaces:** rename with GitNexus `rename`; do not add parallel properties.

- `ClashIssue`: new `ClashHostKind SecondHostKind`; `SecondWallPrefix` → `SecondHostPrefix`, `SecondWallGroup` → `SecondHostGroup`, `IsWallPair` → `IsHostPair => SecondHostKind != ClashHostKind.None`.
- `ClashWallScanSnapshot.FindWallPair` → `FindHostPair(...) : (ClashHostKind Kind, string Prefix)?`, the second host of a local wall+wall or wall+floor clash. `FindHost` prefers the wall in either element order. `CountClash` takes that second host and adds its row under its own kind.
- `ClashWallJoinRules.PairGroup(first, second, ClashHostKind secondKind)`: for a floor, `floor == Skip ? Skip : wall`; for walls unchanged.
- `WallPairCount` → `HostPairCount`; `ClashAutoFixOutcome.Trimmed`; `int ClashAutoFixSummary.Trimmed` (counts in `HasModelChanges`).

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
public void SummaryCountsTrimmedWalls()
{
    var summary = new ClashAutoFixSummary(1);
    summary.Record(new ClashAutoFixStepResult(MakeIssue("A", 1), ClashAutoFixOutcome.Trimmed, ""));

    Assert.True(summary.HasModelChanges);
    Assert.Contains("стена подрезана: 1", summary.FormatSummary());
}
```

In `ClashWallGroupsTests`: wall `СЖМ-1` + floor `ПМ-2` in both orders give host `Wall/СЖМ` and pair `(Floor, "ПМ")`; two floors or a linked floor give no pair. Existing tests follow the renames and new texts: confirmation `Из них пар конструкций: 1`, summary label `геометрия объединена`.

- [ ] **Step 2: Run** the tests. Expected: compile errors for the new members.
- [ ] **Step 3: Implement.** Also: join message «Геометрия объединена.»; the confirmation sentence about resolved status names «отверстия, объединение и подрезку».
- [ ] **Step 4: Run** the tests. Expected: PASS.
- [ ] **Step 5: Commit** `feat(clashworks): select wall-floor pairs for auto-fix`.

### Task 3: Fit a wall by its parameters

**Files:**

- Create: `Revit/ClashWallTrimTask.cs`
- Modify: `Core/ClashWallJoinRules.cs`, `Revit/ClashWallJoinTask.cs` (extract the overlap)
- Test: `ClashWorksModule.Tests/ClashAutoFixTests.cs`

**Interfaces:**

- Produces: `static bool ClashWallJoinRules.IsPrism(double volume, double frontArea, double backArea, double shift, double wallWidth)`: `shift` is the in-plane distance between the two face centroids.
- Produces: `enum ClashWallFit { None, Top, Bottom, Start, End }` and `static ClashWallFit ClashWallJoinRules.Fit((double MinU, double MaxU, double MinZ, double MaxZ) wall, (double MinU, double MaxU, double MinZ, double MaxZ) overlap, double overlapArea, double tolerance)`. `U` runs along the location line from start to end.
- Produces: `static bool ClashWallJoinRules.ExceedsTrim(double du, double dz, double max)`: true when the smaller facade side of an overlap piece is over `max`.
- Produces: `static List<Solid>? Overlap(ExtractedElementGeometry a, ExtractedElementGeometry b)` in `ClashWallJoinTask`, taken out of `Measure`, which calls it. Null when either side has no solids, has meshes, or the boolean fails.
- Produces: `static ClashAutoFixExecutionResult ClashWallTrimTask.Execute(Document document, Wall wall, ClashOpeningElement cutter, ClashWallGroupSettings? groups, ClashOpeningSettings settings, string clash)`.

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

[Theory] // wall is 10 long, 3 high
[InlineData(0, 10, 2.8, 3, 2.0, (int)ClashWallFit.Top)]
[InlineData(0, 10, 0, 0.2, 2.0, (int)ClashWallFit.Bottom)]
[InlineData(0, 0.3, 0, 3, 0.9, (int)ClashWallFit.Start)]
[InlineData(9.7, 10, 0, 3, 0.9, (int)ClashWallFit.End)]
[InlineData(0, 4, 2.8, 3, 0.8, (int)ClashWallFit.None)]   // part of the length
[InlineData(4, 4.3, 0, 3, 0.9, (int)ClashWallFit.None)]   // splits the wall
[InlineData(0, 10, 0, 3, 30.0, (int)ClashWallFit.None)]   // whole wall
[InlineData(0, 10, 2.8, 3, 1.0, (int)ClashWallFit.None)]  // slanted, not a rectangle
public void OnlyAFullStripOnOneSideFitsParameters(
    double minU, double maxU, double minZ, double maxZ, double area, int expected) =>
    Assert.Equal((ClashWallFit)expected,
        ClashWallJoinRules.Fit((0, 10, 0, 3), (minU, maxU, minZ, maxZ), area, 0.001));
```

```csharp
[Theory]
[InlineData(10.0, 3.0, 3.0, false)]
[InlineData(10.0, 3.5, 3.0, true)]
[InlineData(3.5, 3.5, 3.0, true)]
public void TrimDepthIsTheSmallerSide(double du, double dz, double max, bool expected) =>
    Assert.Equal(expected, ClashWallJoinRules.ExceedsTrim(du, dz, max));
```

Tolerances: 1 % for volumes and areas, `Application.ShortCurveTolerance` for lengths.

- [ ] **Step 2: Run** the tests. Expected: compile errors.
- [ ] **Step 3: Implement the rules and `Overlap`** (`Fit` is the decision to ask the user to write). Run the tests. Expected: PASS.
- [ ] **Step 4: Implement `Execute`.** Every rejection is `Skipped` with a Russian reason.
  1. Reject: group not «Авто», stacked member, `GroupId` set, location curve not a `Line`, slanted wall, cutter is a wall parallel to this one.
  2. `Overlap` of the wall with the cutter (`ExtractElementSolidsAndMeshes(cutter.Element, cutter.ToProject)`). Null: reject. Volume at most `ClashOpeningGeometry.MinimumIntersectionVolume`: `AlreadyCurrent`.
  3. `SolidUtils.SplitVolumes`; each piece must pass `IsPrism` with its faces normal to `wall.Orientation`.
  4. Reject if the bounding box of any `wall.FindInserts(true, true, true, true)` element, or of any `FamilyInstance` whose `Host` is this wall, intersects the overlap. Reject a piece where `ExceedsTrim(du, dz, MaxTrimMm)`; this guard runs before the profile too.
  5. `Fit`, only for a single piece on a wall without a profile sketch. `None`: reject (Task 6 sends it to the profile).
  6. One `ClashOpeningTransaction.RunTransaction(..., rollBackCutFailures: true)`, body returns null to roll back:
     - `Top`: reject `WALL_TOP_IS_ATTACHED`; lower `WALL_TOP_OFFSET` when `WALL_HEIGHT_TYPE` is set, else `WALL_USER_HEIGHT_PARAM`.
     - `Bottom`: reject `WALL_BOTTOM_IS_ATTACHED`; raise `WALL_BASE_OFFSET`; when `WALL_HEIGHT_TYPE` is not set, also lower `WALL_USER_HEIGHT_PARAM`.
     - `Start`/`End`: `WallUtils.DisallowWallJoinAtEnd`, then assign a shortened `Line` to `LocationCurve.Curve`; no insert may move.
     - `Regenerate`, then verify as in Global Constraints.
  - Success: `Trimmed`, «Смещение стены изменено.» or «Конец стены передвинут.», `wall.Id`.
- [ ] **Step 5: Run** `npm run typecheck`. Expected: 0 warnings, 0 errors.
- [ ] **Step 6: Commit** `feat(clashworks): fit wall offsets and ends under a clash`.

### Task 4: Route auto-fix to join, then trim

**Files:**

- Modify: `Revit/ClashWallJoinTask.cs`, `Revit/ClashOpeningTask.cs` (`ClashAutoFixExecutionResult`, `ExecuteAutoFix`), `Revit/ClashFocusHandler.cs` (`HandleAutoFixStep`)
- Modify: `Docs/ClashWorks.md` (rule 8), `ClashWorksModule/AGENTS.md`, the spec status

**Interfaces:**

- `ClashWallJoinTask.Execute(Document, ClashOpeningElement first, ClashOpeningElement second, ClashWallGroupSettings?, ClashOpeningSettings, string clash)`: the single entry for a local basic wall against a wall or floor. It calls `ClashWallTrimTask.Execute` itself; the result carries no signal field for it.
- `ClashAutoFixExecutionResult` gains `bool RequiresClearCheck = false` (set for every `Joined`, `Trimmed` and `AlreadyCurrent` from the wall path) and `bool Abort = false` (maps to `ClashAutoFixStepResult.Aborted`).

- [ ] **Step 1: One branch in `ExecuteAutoFix`** replaces the current wall-pair branch: a local basic wall and another wall or floor, local or linked, in either order.
- [ ] **Step 2: Inside the join task.**

| Pair                                    | Action                                                                             |
| --------------------------------------- | ---------------------------------------------------------------------------------- |
| two local basic walls                   | join (who cuts: `FirstCuts`); trim the cut wall on refusal                         |
| local basic wall + local floor          | join, the floor cuts, allowed by `CanJoin(floorGroup, wallGroup)`; trim on refusal |
| local basic wall + linked wall or floor | trim                                                                               |

«Refusal» means only: the intersection remained, or Revit rejected the join. Groups, duplicate and stacked wall stay `Skipped`. One join-and-verify method serves both local rows; `Classify` takes an `Element` and a host kind; no duplicate check for a floor. If the trim also skips, the message holds both reasons.

- [ ] **Step 3: Status check.** In `HandleAutoFixStep`, run the `CheckNoIntersection` loop (row and `Inner`, every link instance) when the mode is «Отверстие» **or** `RequiresClearCheck`; add `Trimmed` to the `canMarkResolved` outcomes.
- [ ] **Step 4: Run** `npm run typecheck`, `npm test`, and `dotnet build RevitBIMFusion.sln -c Debug.R19 -warnaserror -p:LaunchRevit=false -p:DeployAddin=false -p:DeployRevitAddin=false`. Expected: all pass.
- [ ] **Step 5: Check in Revit 2023**, each case followed by Undo: floor above and below the wall (connected and unconnected top); thinner wall ending inside a thicker one; linked floor; wall with a door at the trimmed side; second run («уже актуально»); the Review Focus lines; and as «Вручную»: attached top, overlap in the middle, crossing at an angle, linked duplicate wall.
- [ ] **Step 6: Update the docs and commit** `feat(clashworks): trim walls in auto-fix`.

### Task 5: Spike — rollback of a sketch edit (gate)

**Files:** `Revit/ClashWallProfileSpike.cs` and one line at the top of `ExecuteAutoFix`, both temporary and never committed (already in the working tree and deployed for Revit 2023). Modify the spec with the result.

- [ ] **Step 1: The user runs auto-fix** in a copy of the model on a wall pair with a plain rectangular wall. The spike logs three variants: `A rollback`, `B refused commit`, `C assimilate`.
- [ ] **Step 2: Read the log** in `Документы/RevitBIMFusion/Logs/CLASH/`. Expected: A and B leave `sketch=-1` and the same `topZ`; C leaves the top 1 ft lower; the user sees exactly one Undo entry `spike C assimilate`, and Undo restores a wall with no sketch.
- [ ] **Step 3: Write the observed result** into the spec, delete the spike file, restore `ClashOpeningTask.cs`, rebuild and redeploy.
- [ ] **Gate:** if `Start` throws or a rollback leaves changes, stop and take the result back to the user.

### Task 6: Trim by profile

**Files:**

- Create: `Revit/ClashWallProfileTask.cs`
- Modify: `Core/ClashWallJoinRules.cs`, `Revit/ClashWallTrimTask.cs` (step 5 calls the profile), `Revit/ClashOpeningTransaction.cs` (make `RollBackTaskFailures` internal), `Docs/ClashWorks.md`
- Test: `ClashWorksModule.Tests/ClashAutoFixTests.cs`

**Interfaces:**

- Produces: `static bool ClashWallJoinRules.IsEdgeTrim(int solids, int loopsBefore, int loopsAfter)`.
- Produces: `static ClashAutoFixExecutionResult ClashWallProfileTask.Execute(Document document, Wall wall, IReadOnlyList<PlanarFace> overlapFaces, double overlapVolume, string clash)`: front faces of the checked overlap pieces. In `REVIT2019` it returns `Skipped`, so callers carry no `#if`.

- [ ] **Step 1: Write the failing test.**

```csharp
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

- [ ] **Step 2: Run** the tests, implement the rule, run again. Expected: compile error, then PASS.
- [ ] **Step 3: Implement `Execute`.**
  1. Reject: `SketchId` invalid and `!CanHaveProfileSketch()`.
  2. Own `TransactionGroup` «Подрезка профиля стены» (not `TransactionHelper.TryTransactionGroup`: it drops the rollback status). If there is no sketch, `CreateProfileSketch` through `ClashOpeningTransaction.RunTransaction(..., rollBackCutFailures: true)`.
  3. New contour: extrude `sketch.Profile` loops 1 ft along the plane normal; extrude each overlap face, moved onto the sketch plane, the same way; `Difference`; loops of the face facing the normal, moved back 1 ft. Reject unless `IsEdgeTrim` and every inner loop is unchanged (same curve ends and midpoints). Merge collinear adjoining segments.
  4. `SketchEditScope.Start`; in one `RunTransaction`: keep each `ModelCurve` that matches a new curve, `SetGeometryCurve(curve, true)` on one that only got shorter or longer along its line, delete the rest, `NewModelCurve` the missing ones. `scope.Commit` with `RollBackTaskFailures { AnyCutFailure = true }`.
  5. Verify as in Global Constraints, then `Assimilate`, check `Committed`, return `Trimmed`, «Профиль стены изменён.», `wall.Id`.
  - Any `ApplicationException` or `ClashOpeningException` (short curves included): `scope.Cancel()` if active.
  - Every exit after step 2 that is not `Trimmed` rolls the group back. A status other than `RolledBack` returns `Failed` with `Abort: true`.
- [ ] **Step 4: Run** `npm run typecheck`, `npm test`, the R19 build. Expected: all pass.
- [ ] **Step 5: Check in Revit 2023:** notch at an edge; slanted contour; a wall that already has a profile; second run; Undo; corner joins; as «Вручную»: overlap in the middle, a non-cutting face family at the cut.
- [ ] **Step 6: Update the docs and commit** `feat(clashworks): trim wall profiles in auto-fix`.

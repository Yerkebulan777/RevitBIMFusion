# Wall Join in Auto-Fix Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Auto-fix resolves clashes between two local basic walls by joining their geometry.

**Architecture:** Pure selection and ordering rules go to `Core`; a new `Revit/ClashWallJoinTask.cs` runs one pair in one transaction. `ClashOpeningTask.ExecuteAutoFix` routes wall pairs to it, so the existing step loop, stop button and status write stay as they are.

**Tech Stack:** C# 14, Revit API (`JoinGeometryUtils`, `BooleanOperationsUtils`), xUnit.

**Spec:** [2026-12-23-wall-join-autofix-design.md](../specs/2026-12-23-wall-join-autofix-design.md)

## Global Constraints

- Only pairs where both walls are `WallKind.Basic` and belong to the active model. Links, floors, curtain and stacked walls, manual buttons and the preview do not change.
- Same behaviour in the «Задание» and «Отверстие» modes.
- Duplicate: common volume is at least 95 % of the smaller wall.
- UI and log-facing Russian texts follow the surrounding code; counter label «стены объединены».
- Before editing a symbol run GitNexus `impact`; before each commit run `detect_changes` ([AGENTS.md](../../../AGENTS.md)).
- Build with `npm run typecheck`; tests with `dotnet test ClashWorksModule.Tests`.

## Review Focus

Revit refuses or changes these; no unit test reaches them, so Task 3 checks them by hand.

- Wall in a group or owned by another user: the row goes to «Вручную», the model is unchanged, the run continues.
- The same two walls in two report rows: the second row is «уже актуально».
- Member of a stacked wall (`IsStackedWallMember`): skipped with a reason.
- Walls that only touch: nothing changes, the row counts as «уже актуально».
- Cut wall hosting a door or window inside the overlap: the insert survives, or the transaction rolls back.

---

### Task 1: Pair selection

**Files:**

- Modify: `ClashWorksModule/Core/ClashIssue.cs`, `Core/ClashWallGroups.cs`, `Core/ClashAutoFix.cs`, `Ui/ClashReviewViewModel.cs` (`ApplyWallScan` and the save of group rules)
- Test: `ClashWorksModule.Tests/ClashAutoFixTests.cs`, `ClashWallGroupsTests.cs`

**Interfaces:**

- Produces: `string? ClashIssue.SecondWallPrefix`, `ClashWallGroup ClashIssue.SecondWallGroup` (not None only for a wall pair), `bool ClashIssue.IsWallPair => SecondWallPrefix is not null`.
- Produces: `ClashWallScanSnapshot.FindWallPair(issue, projectKey, hostById) : (string First, string Second)?`: both elements local, different IDs, both `ClashHostKind.Wall`.
- Produces: `int ClashAutoFixPlan.WallPairCount`.

- [ ] **Step 1: Write the failing tests.** `MakeIssue` gets `ClashWallGroup? second = null`, which sets `SecondWallPrefix = "X"` and `SecondWallGroup`.

```csharp
[Theory]
[InlineData(ClashWallGroup.Cut, ClashWallGroup.Manual, 1, 0, 0)]
[InlineData(ClashWallGroup.Manual, ClashWallGroup.Cut, 1, 0, 0)]
[InlineData(ClashWallGroup.Cut, ClashWallGroup.Skip, 0, 1, 0)]
[InlineData(ClashWallGroup.Skip, ClashWallGroup.Cut, 0, 1, 0)]
[InlineData(ClashWallGroup.Manual, ClashWallGroup.Manual, 0, 0, 1)]
public void BuildPlanSelectsWallPairsByBothGroups(ClashWallGroup first, ClashWallGroup second, int candidates, int skip, int manual)
{
    ClashAutoFixPlan plan = ClashAutoFix.BuildPlan([MakeIssue("A", 1, wallGroup: first, second: second)], ProjectKey, new ClashOpeningSettings());

    Assert.Equal((candidates, candidates, skip, manual),
        (plan.Candidates.Count, plan.WallPairCount, plan.SkippedWallSkipCount, plan.SkippedWallManualCount));
}
```

In `ClashWallGroupsTests`, `FindWallPairNeedsTwoLocalWalls`: two local walls with marks `СЖМ-1` and `ПМ-2` give `("СЖМ", "ПМ")`; wall + floor, wall + linked element and the same ID twice give `null`. In the existing confirmation test assert the line `Из них пар стен (объединение): 1` for a plan with one pair and no such line without pairs.

- [ ] **Step 2: Run** `dotnet test ClashWorksModule.Tests`. Expected: compile errors for the new members.
- [ ] **Step 3: Implement.** `BuildPlan` for `IsWallPair`: either group Skip → skip count; otherwise neither group Cut → manual count; otherwise candidate. Both view model places set `SecondWall*` next to `WallGroup`.
- [ ] **Step 4: Run** the tests. Expected: PASS.
- [ ] **Step 5: Commit** `feat(clashworks): select wall pairs for auto-fix`.

### Task 2: Join one pair

**Files:**

- Create: `ClashWorksModule/Core/ClashWallJoinRules.cs`, `ClashWorksModule/Revit/ClashWallJoinTask.cs`
- Modify: `Core/ClashAutoFix.cs`, `Revit/ClashOpeningTask.cs` (`ClashAutoFixExecutionResult`, `ExecuteAutoFix`), `Revit/ClashFocusHandler.cs` (`HandleAutoFixStep`), `ClashWorksModule.Tests.csproj` (link the rules file)
- Test: `ClashWorksModule.Tests/ClashAutoFixTests.cs`

**Interfaces:**

- Produces: `static bool ClashWallJoinRules.IsDuplicate(double common, double firstVolume, double secondVolume)`.
- Produces: `static bool ClashWallJoinRules.FirstCuts(double firstWidth, double secondWidth, bool? firstAlreadyCuts, long firstId, long secondId)`; `firstAlreadyCuts` is null for walls not joined.
- Produces: `ClashAutoFixOutcome.Joined`, `int ClashAutoFixSummary.Joined`; it counts in `HasModelChanges`.
- Produces: `bool ClashAutoFixExecutionResult.RequiresIntersectionCheck = false`.
- Produces: `static ClashAutoFixExecutionResult ClashWallJoinTask.Execute(Document document, Wall first, Wall second, ClashWallGroupSettings? settings, string clash)`.

- [ ] **Step 1: Write the failing tests.**

```csharp
[Theory]
[InlineData(95, 100, 500, true)]
[InlineData(94, 100, 500, false)]
[InlineData(95, 500, 100, true)]
public void WallDuplicateIsMeasuredAgainstSmallerWall(double common, double first, double second, bool expected) =>
    Assert.Equal(expected, ClashWallJoinRules.IsDuplicate(common, first, second));

[Theory]
[InlineData(0.4, 0.2, false, 2, 1, true)]   // thicker wins over current order
[InlineData(0.2, 0.4, true, 1, 2, false)]
[InlineData(0.2, 0.2, true, 2, 1, true)]    // equal: keep current order
[InlineData(0.2, 0.2, false, 1, 2, false)]
[InlineData(0.2, 0.2, null, 1, 2, true)]    // equal, not joined: lower ID
[InlineData(0.2, 0.2, null, 2, 1, false)]
public void ThickerWallCuts(double first, double second, bool? already, long firstId, long secondId, bool expected) =>
    Assert.Equal(expected, ClashWallJoinRules.FirstCuts(first, second, already, firstId, secondId));

[Fact]
public void SummaryCountsJoinedWalls()
{
    var summary = new ClashAutoFixSummary(1);
    summary.Record(new ClashAutoFixStepResult(MakeIssue("A", 1), ClashAutoFixOutcome.Joined, ""));

    Assert.True(summary.HasModelChanges);
    Assert.Contains("стены объединены: 1", summary.FormatSummary());
}
```

Widths within 1e-6 ft are equal.

- [ ] **Step 2: Run** the tests. Expected: compile errors.
- [ ] **Step 3: Implement the rules and the counter** (add `case Joined` to `Record`, which otherwise counts it as `Failed`).
- [ ] **Step 4: Implement `ClashWallJoinTask.Execute`.** In order:
  1. `Skipped` if either wall `IsStackedWallMember`.
  2. Common volume: sum of `Intersect` over all solid pairs from `ClashGeometryExtractor.ExtractElementSolidsAndMeshes`. No solids, any mesh or a Revit exception → `Skipped`. At most `ClashOpeningGeometry.MinimumIntersectionVolume` → `AlreadyCurrent` with the check flag.
  3. Duplicate → `Skipped` («Дубликат стены: удалите лишнюю вручную.»).
  4. Pick the cutting wall. If settings are given, re-read both marks: either `Skip`, or the cut wall not `Cut` → `Skipped`.
  5. `ClashOpeningTransaction.RunTransaction`: `JoinGeometry` if not `AreElementsJoined`; `SwitchJoinOrder` if `IsCuttingElementInJoin(cutting, cut)` is false; `Regenerate`; measure the common volume again; still above the minimum → return `null` (rollback) → `Skipped`. Catch `ClashOpeningException` → `Skipped` with its message.
  6. `Joined` with the check flag and the cut wall's ID.
- [ ] **Step 5: Route.** In `ExecuteAutoFix`, before `IsOpeningPair`: both elements are `Wall { WallType.Kind: WallKind.Basic }` with `Link is null` → return `ClashWallJoinTask.Execute`. In `HandleAutoFixStep`, `Joined` may mark resolved, and `CheckNoIntersection` runs when `LocalHostMode == Opening || execution.RequiresIntersectionCheck`.
- [ ] **Step 6: Run** `dotnet test ClashWorksModule.Tests` and `npm run typecheck`. Expected: PASS, 0 warnings.
- [ ] **Step 7: Commit** `feat(clashworks): join clashing walls in auto-fix`.

Add to the Task 2 commit the docs of Task 3, Step 1: AGENTS.md requires docs with a behaviour change.

### Task 3: Docs and Revit check

**Files:**

- Modify: `Docs/ClashWorks.md` (rule 8 and the auto-fix text), `ClashWorksModule/AGENTS.md`, the spec status line

- [ ] **Step 1: Docs.** Rule 8 says auto-fix also joins two local basic walls; state group, thickness, duplicate and rollback rules.
- [ ] **Step 2: Check in Revit 2023** (`dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c "Debug.R23"`): crossing walls, overlap along the axis, duplicate, already joined pair, Undo, plus the five Review Focus lines. Report each result; anything not run is reported as not run.

## Known limit

The list shows and filters a wall pair by the first wall's group only; the second wall's group affects only auto-fix.

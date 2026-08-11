# Room Line Merger Simplification Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the duplicated generic/domain line models with one `RoomLine` and merge nearest compatible room-line neighbors first without changing geometric thresholds or downstream filtering.

**Architecture:** `RoomLineMerger` owns the greedy nearest-pair queue and domain aggregation. `GeometryUtils` retains reusable coordinate math. A flat `RoomBoundarySegment` list is the sole payload throughout the room pipeline.

**Tech Stack:** C# latest with PolySharp, net47/net48/net8.0-windows, Autodesk Revit API, GeometryUtils/netstandard2.0, xUnit.

## Global Constraints

- Preserve Revit 2019, 2023, and 2026 builds (`Debug.R19`, `Debug.R23`, `Debug.R26`).
- Keep parallel tolerance at 3°, bridge Δperp at 300 mm, overlap Δperp at 500 mm, and along-gap at 1000 mm.
- Select candidates by `AlongGap`, then `PerpGap`, then stable line ids.
- Recalculate the group's comparison offset immediately after each pair merge.
- Keep final draw `PerpOffset` separate from internal `MergePerpOffset`.
- Do not add packages, fallback branches, pass limits, or filtering before merge.
- Follow `STYLEGUIDE.md`; explanatory comments remain concise and in Russian.

---

### Task 1: Preserve pure geometric invariants after deleting the generic merger

**Files:**
- Rename: `AutoDimensionModule.Tests/ParallelLineMergerTests.cs` → `AutoDimensionModule.Tests/SegmentMergePredicateTests.cs`

**Interfaces:**
- Protects: `SegmentMergePredicate.ProjectInto`, `AlongConnected`, and `WeightedPerpOffset`.

- [ ] **Step 1: Replace obsolete generic-merger tests with predicate tests**

Replace the generic merger tests with tests that assert projection into another orthonormal basis and length-weighted offset:

```csharp
[Fact]
public void ProjectInto_rebases_coordinates_without_origin_distance_error()
{
    (double alongMin, double alongMax, double perpOffset) = SegmentMergePredicate.ProjectInto(
        new TopologyPoint(1, 0),
        new TopologyPoint(0, 1),
        new TopologyPoint(1, 0),
        new TopologyPoint(0, 1),
        100, 200, 20);

    Assert.Equal(100, alongMin);
    Assert.Equal(200, alongMax);
    Assert.Equal(20, perpOffset);
}

[Fact]
public void WeightedPerpOffset_favours_the_longer_segment()
{
    double offset = SegmentMergePredicate.WeightedPerpOffset([(0, 10), (100, 1)]);

    Assert.Equal(100.0 / 11.0, offset, precision: 10);
}

[Fact]
public void Candidate_tuple_prefers_along_gap_then_perp_gap_then_ids()
{
    var ordered = new SortedSet<(double AlongGap, double PerpGap, int LeftId, int RightId)>
    {
        (0.2, 0.3, 1, 7),
        (0.2, 0.1, 2, 8),
        (0.1, 0.4, 4, 9),
    };

    Assert.Equal((0.1, 0.4, 4, 9), ordered.Min);
}
```

- [ ] **Step 2: Run the tests and verify GREEN**

Run: `dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj -c Debug.R26 --no-restore`

Expected: all tests pass.

- [ ] **Step 3: Keep the tests with the final refactoring commit**

```powershell
git add AutoDimensionModule.Tests/SegmentMergePredicateTests.cs
```

### Task 2: Flatten room-line models and build offset lines directly

**Files:**
- Modify: `AutoDimensionModule/Models/DimensionModels.cs`
- Modify: `AutoDimensionModule/Services/RoomOffsetLineBuilder.cs`

**Interfaces:**
- Produces: `RoomLine(Direction, Perpendicular, AlongMin, AlongMax, PerpOffset, Segments)` with internal `MergePerpOffset`.
- Removes: `RoomPayload`, `RoomLineConversions`, `OffsetMm` from the line model.

- [ ] **Step 1: Replace the model with a flat line**

Keep `RoomBoundarySegment` unchanged. Replace `RoomPayload`, the old `RoomLine`, and conversions with a single record:

```csharp
internal sealed record RoomLine(
    TopologyPoint Direction,
    TopologyPoint Perpendicular,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    IReadOnlyList<RoomBoundarySegment> Segments)
{
    public BoundaryWeight Weight { get; } = ResolveWeight(Segments);
    public RoomBoundarySegment Dominant { get; } = ResolveDominant(Segments);
    public IReadOnlyList<Room> Rooms { get; } = ResolveRooms(Segments);
    internal double MergePerpOffset { get; init; } = PerpOffset;
}
```

Implement the three resolvers with loops. `ResolveRooms` puts the dominant room first and de-duplicates remaining rooms by `ElementId` without LINQ in a hot path.

- [ ] **Step 2: Build `RoomLine` directly from its boundary geometry**

In `TryBuildOffsetLine`, replace placeholder payload and conversions with:

```csharp
TopologyPoint direction = (end - start).Normalize();
if (direction.X < -1e-9 || (Math.Abs(direction.X) < 1e-9 && direction.Y < 0))
{
    direction = direction.Negate();
}

var perpendicular = new TopologyPoint(-direction.Y, direction.X);
if (hint.Dot(perpendicular) < 0)
{
    perpendicular = perpendicular.Negate();
}

double alongStart = start.Dot(direction);
double alongEnd = end.Dot(direction);
double roomAreaM2 = UnitManager.FootSqToMeterSq(boundary.Room.Area);
double faceLengthMm = UnitManager.FootToWholeMm(finish.ApproximateLength);
(double perpOffset, _) = ResolveOffsetPerpCoord(
    finish.Evaluate(0.5, true),
    TopologyXyz.ToXyz(perpendicular),
    roomAreaM2,
    faceLengthMm);

line = new RoomLine(
    direction,
    perpendicular,
    Math.Min(alongStart, alongEnd),
    Math.Max(alongStart, alongEnd),
    perpOffset,
    [boundary]);
```

- [ ] **Step 3: Build `Debug.R23` to expose all broken consumers**

Run: `dotnet build AutoDimensionModule/AutoDimensionModule.csproj -c Debug.R23 --no-restore`

Expected: failures are limited to `RoomLineMerger` references to `CanonicalLine<RoomPayload>` and removed conversions.

### Task 3: Implement optimized nearest-neighbor greedy merge

**Files:**
- Replace: `AutoDimensionModule/Services/RoomLineMerger.cs`
- Delete: `GeometryUtils/CanonicalLine.cs`
- Delete: `GeometryUtils/ParallelLineMerger.cs`

**Interfaces:**
- Consumes: flat `RoomLine` and standard tuple candidates.
- Produces: `List<RoomLine> MergeOffsetLines(IReadOnlyList<RoomLine> rawLines, ILogger? logger = null)`.

- [ ] **Step 1: Add the active-line queue loop**

Use `Dictionary<int, RoomLine>` for active groups and `SortedSet<(double AlongGap, double PerpGap, int LeftId, int RightId)>` for candidates. Seed every compatible initial pair. Repeatedly remove `candidates.Min`; skip it when either id is inactive; otherwise merge the pair, remove both ids, assign a monotonically increasing id to the group, and test only the new group against active lines.

```csharp
while (candidates.Count > 0)
{
    var candidate = candidates.Min;
    _ = candidates.Remove(candidate);

    if (!active.TryGetValue(candidate.LeftId, out RoomLine? left)
        || !active.TryGetValue(candidate.RightId, out RoomLine? right))
    {
        continue;
    }

    _ = active.Remove(candidate.LeftId);
    _ = active.Remove(candidate.RightId);
    RoomLine merged = MergePair(left, right);
    int mergedId = nextId++;

    foreach ((int otherId, RoomLine other) in active)
    {
        AddCandidate(candidates, mergedId, merged, otherId, other);
    }

    active[mergedId] = merged;
}
```

Checking both ids before removal keeps active state correct for stale candidates.

- [ ] **Step 2: Implement symmetric candidate geometry**

Select the longer line as the projection frame. Project the other line with `SegmentMergePredicate.ProjectInto`, using `MergePerpOffset`. Reject non-parallel or opposite-normal pairs. Compute:

```csharp
bool overlapping = frame.AlongMin <= itemAlongMax && itemAlongMin <= frame.AlongMax;
double perpGap = Math.Abs(frame.MergePerpOffset - itemPerpOffset);
double perpThreshold = overlapping ? overlapParallelOffsetFt : parallelOffsetFt;
double alongGap = overlapping
    ? 0
    : Math.Max(itemAlongMin - frame.AlongMax, frame.AlongMin - itemAlongMax);
```

Reject when `perpGap > perpThreshold` or `alongGap > collinearGapFt`. Add the candidate with the computed metrics.

- [ ] **Step 3: Merge one pair and immediately refresh comparison offset**

Project both input lines into the longer frame. Combine along bounds and segment lists. Calculate draw offset directly without a temporary tuple list:

```csharp
double leftLength = leftMax - leftMin;
double rightLength = rightMax - rightMin;
double drawPerpOffset = ((leftPerp * leftLength) + (rightPerp * rightLength))
    / (leftLength + rightLength);
```

Create the merged `RoomLine`, then set `MergePerpOffset` from `RoomOffsetLineBuilder.ResolveOffsetPerpCoord` using the dominant segment midpoint, dominant room area, merged length, and merged perpendicular.

- [ ] **Step 4: Preserve logging with meaningful counters**

Log raw count, final group count, and successful pair-merge count:

```csharp
logger?.LogDebug(
    "merge ближайших (после offset): {Raw} офсетнутых линий → {Groups} групп; объединений {Merges}",
    rawLines.Count,
    result.Count,
    merges);
```

- [ ] **Step 5: Run tests and `Debug.R23` build**

Run:

```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj -c Debug.R26 --no-restore
dotnet build AutoDimensionModule/AutoDimensionModule.csproj -c Debug.R23 --no-restore
```

Expected: tests and build pass; no references to `CanonicalLine`, `RoomPayload`, or `ParallelLineMerger` remain in C# files.

- [ ] **Step 6: Commit the complete code refactoring once**

```powershell
git add AutoDimensionModule/Models/DimensionModels.cs AutoDimensionModule/Services/RoomOffsetLineBuilder.cs AutoDimensionModule/Services/RoomLineMerger.cs GeometryUtils/CanonicalLine.cs GeometryUtils/ParallelLineMerger.cs AutoDimensionModule.Tests/SegmentMergePredicateTests.cs
git commit -m "refactor(merge): merge nearest room lines directly"
```

### Task 4: Align documentation and run full verification

**Files:**
- Modify: `AutoDimensionModule/AGENTS.md`
- Modify: `GeometryUtils/AGENTS.md`
- Modify: `Docs/AutoDimension-Rooms.md`
- Modify: `AutoDimensionModule.Tests/DocsLogConsistencyTests.cs` only if the changed merge log is asserted there.

**Interfaces:**
- Documents the final `RoomLine` model, nearest-pair ordering, queue complexity, and separate draw/comparison offsets.

- [ ] **Step 1: Remove stale model and union-find descriptions**

Replace references to `CanonicalLine<T>`, `RoomPayload`, `RoomLineConversions`, `ParallelLineMerger`, union-find passes, and pass counts. Describe the greedy queue ordering and `O(n² log n)` upper bound.

- [ ] **Step 2: Update exact log text assertions**

If `DocsLogConsistencyTests` contains the old merge format, replace it with `merge ближайших (после offset)` and the new placeholders `{Raw}`, `{Groups}`, `{Merges}`.

- [ ] **Step 3: Run formatting and the full supported matrix**

Run:

```powershell
dotnet format RevitBIMFusion.sln --no-restore
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj -c Debug.R26 --no-restore
dotnet build -c Debug.R19 --no-restore
dotnet build -c Debug.R23 --no-restore
dotnet build -c Debug.R26 --no-restore
```

Expected: all commands exit with code 0.

- [ ] **Step 4: Verify graph and diff scope**

Run `GitNexus detect_changes({scope: "compare", base_ref: "master"})` before the final commit. Expected changed scope: room-line model, builder, merger, deleted generic merger types, tests, and the three algorithm docs only.

- [ ] **Step 5: Commit documentation and final cleanup**

```powershell
git add AutoDimensionModule/AGENTS.md GeometryUtils/AGENTS.md Docs/AutoDimension-Rooms.md AutoDimensionModule.Tests/DocsLogConsistencyTests.cs Docs/superpowers/plans/2026-08-11-room-line-merger-simplification.md
git commit -m "docs: describe nearest room line merge"
```

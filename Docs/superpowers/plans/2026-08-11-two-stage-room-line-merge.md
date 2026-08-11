# Two-Stage Room Line Merge Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give nearest-neighbour room-line merging priority to pairs inside the same room before merging groups across rooms.

**Architecture:** MergeOffsetLines remains the only public entry point. It first partitions raw lines by Dominant.Room.Id and sends each partition through one shared MergeNearest loop; it then sends all first-stage results through that same loop without a room restriction. MergeNearest owns candidate ordering and recalculation, so no second merger type or candidate model is introduced.

**Tech Stack:** C#; Autodesk Revit API; SortedSet; xUnit; .NET Framework 4.7 / 4.8 and .NET 8 Windows.

## Global Constraints

- Do not add record classes, interfaces, dependencies, numerical thresholds or fallback branches.
- Preserve the existing geometric predicates, post-merge filtering and wall extension.
- Do not filter lines between the two merge stages; every raw line remains a bridge.
- MergePerpOffset must be recomputed after every pair merge using the new group length.
- Keep all code comments in Russian and comply with STYLEGUIDE.md.
- Before editing MergeOffsetLines, run GitNexus impact analysis; before committing, run detect_changes against master.
- Verify Debug.R19, Debug.R23, Debug.R26 and AutoDimensionModule.Tests.

---

### Task 1: Split the existing greedy cycle into two explicit stages

**Files:**

- Modify: AutoDimensionModule/Services/RoomLineMerger.cs:17-90
- Modify: Docs/AutoDimension-Rooms.md:26, 48, 245-306, 386-387, 440
- Modify: AutoDimensionModule/AGENTS.md:35, 47
- Test: AutoDimensionModule.Tests/DocsLogConsistencyTests.cs

**Interfaces:**

- Consumes: MergeOffsetLines(IReadOnlyList<RoomLine> rawLines, ILogger? logger = null).
- Produces: the unchanged public signature and two private methods: MergeInsideRooms(IReadOnlyList<RoomLine> rawLines, out int merges) and MergeNearest(IReadOnlyList<RoomLine> rawLines, out int merges).

- [ ] **Step 1: Write the failing documentation-log assertion**

In Docs/AutoDimension-Rooms.md, replace the one-stage diagnostic with the exact future format:

```text
merge по помещениям и общий: {Raw} офсетнутых линий → {InsideRooms} после помещений → {Groups} групп; объединений {RoomMerges} + {GlobalMerges}
```

Run:

```powershell
dotnet test AutoDimensionModule.Tests\AutoDimensionModule.Tests.csproj -c Debug.R26
```

Expected: DocsLogConsistencyTests.LogStringsInDocsMatchCodeFormatStrings fails because the code still emits the old format string.

- [ ] **Step 2: Implement the minimal two-stage orchestration**

Replace the body of MergeOffsetLines with the following structure. Move the current active-dictionary and SortedSet loop to MergeNearest; its merge count is returned through the out parameter.

```csharp
public static List<RoomLine> MergeOffsetLines(IReadOnlyList<RoomLine> rawLines, ILogger? logger = null)
{
    List<RoomLine> insideRooms = MergeInsideRooms(rawLines, out int roomMerges);
    List<RoomLine> result = MergeNearest(insideRooms, out int globalMerges);

    logger?.LogDebug(
        "merge по помещениям и общий: {Raw} офсетнутых линий → {InsideRooms} после помещений → {Groups} групп; объединений {RoomMerges} + {GlobalMerges}",
        rawLines.Count,
        insideRooms.Count,
        result.Count,
        roomMerges,
        globalMerges);

    return result;
}
```

Implement MergeInsideRooms with one Dictionary<ElementId, List<RoomLine>> and one ordered List<ElementId>. Add each Room.Id to the list when it first appears; invoke MergeNearest for each list in that order. This preserves deterministic input order without relying on Dictionary enumeration. MergeNearest must return an empty list for empty input, seed candidates only from its own input, and recompute candidates only for its newly created group.

- [ ] **Step 3: Run the now-green documentation-log test**

Run:

```powershell
dotnet test AutoDimensionModule.Tests\AutoDimensionModule.Tests.csproj -c Debug.R26 --no-restore
```

Expected: all tests pass, including DocsLogConsistencyTests.LogStringsInDocsMatchCodeFormatStrings.

- [ ] **Step 4: Update algorithm documentation and module guide**

In Docs/AutoDimension-Rooms.md replace statements that say “сквозь комнаты” with the two stages: first the greedy merge inside each Room.Id until its queue is empty, then the greedy merge of all resulting groups until its queue is empty. State that a first-stage group already has a recalculated MergePerpOffset before entering the global stage, and that no filtering occurs between stages.

Update the mermaid pipeline to show two merge nodes. Update the RoomLineMerger row in AutoDimensionModule/AGENTS.md with the same order. Do not change numeric thresholds, filtering, or line extension.

- [ ] **Step 5: Manually verify the domain behaviour in Revit**

On a Floor Plan containing two adjacent rooms, create at least two mergeable collinear finish segments in one room and a geometrically closer mergeable segment in the adjacent room. Run **Auto Dimension** and verify the DIM log has the new two-stage format: the first count decreases from {Raw} to {InsideRooms}, then the global stage produces {Groups}. Confirm that no line is discarded until RoomBoundaryFilter.Apply runs.

- [ ] **Step 6: Run full verification and commit**

Run:

```powershell
dotnet format RevitBIMFusion.sln --no-restore
dotnet build RevitBIMFusion.sln -c Debug.R19
dotnet build RevitBIMFusion.sln -c Debug.R23
dotnet build RevitBIMFusion.sln -c Debug.R26
dotnet test AutoDimensionModule.Tests\AutoDimensionModule.Tests.csproj -c Debug.R26 --no-restore
```

Then run GitNexus detect_changes({ scope: "compare", base_ref: "master" }), inspect that only room merge and documentation are affected, and commit:

```powershell
git add -- AutoDimensionModule/Services/RoomLineMerger.cs Docs/AutoDimension-Rooms.md AutoDimensionModule/AGENTS.md AutoDimensionModule.Tests/DocsLogConsistencyTests.cs
git commit -m "feat: merge room lines by room first"
```


# Dense Label Stack Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Consecutive short labels on one dimension chain with the same visible character count stack on increasing perpendicular rows, keeping the current along shift and collision probes.

**Architecture:** `CharCount` rides on `LayoutLabel`. `LabelClassifier` tags runs with `StackGroupId`. `LabelBatchLayout.PlaceLabel` lets the first short in a group pick a slot with the existing candidate ranking; later members of that group try the same `AlongShift`/`Side` at a higher `Row` before falling back to the current pool. Snapshot copies `ValueString.Length` into `CharCount`. Proxy width stays 3 characters.

**Tech Stack:** C# (net47/net48/net8.0-windows production, net8.0 tests), xUnit, Revit API `DimensionSegment.ValueString`.

**Spec:** `docs/superpowers/specs/2026-09-18-dense-label-stack-design.md`

## Global Constraints

- Clear → simple → efficient (`STYLEGUIDE.md`). One pass with local conditions; no new slot types; no `LabelLayoutConfig` step/cap changes.
- Tests only in `AutoDimensionModule.Tests` (net8.0). Run: `dotnet test AutoDimensionModule.Tests`.
- `DimensionTextPositions` is not tes-linked; `CharCount = 0` default keeps existing layout tests unchanged.
- Docs in the same change as the code: `Docs/AutoDimension-TextLayout.md`, `AutoDimensionModule/AGENTS.md`.
- Do not commit unless the user asks; skip commit steps until then.

## File map

| File | Responsibility |
|------|----------------|
| `AutoDimensionModule/Services/TextLayout/LabelLayoutConfig.cs` | `VisibleCharCount(string?)` |
| `AutoDimensionModule/Services/TextLayout/LabelLayoutModels.cs` | `TextLayoutSegment.CharCount`, `LayoutLabel.CharCount`, `LabelRole.StackGroupId` |
| `AutoDimensionModule/Services/TextLayout/LabelClassifier.cs` | Assign `StackGroupId` on consecutive short runs |
| `AutoDimensionModule/Services/TextLayout/LabelBatchLayout.cs` | Follower lock: same along/side, higher row, same probes |
| `AutoDimensionModule/Services/DimensionTextPositions.cs` | Read `ValueString` into `CharCount` |
| `AutoDimensionModule/Services/DimensionTextLayoutSession.cs` | Pass `CharCount` into `LayoutLabel` |
| `AutoDimensionModule.Tests/LabelStackColumnTests.cs` | Spec scenarios 1–7 (pure layout) |
| `Docs/AutoDimension-TextLayout.md` | Stack rule |
| `AutoDimensionModule/AGENTS.md` | One line on the TextLayout row |

---

### Task 1: CharCount, StackGroupId, classifier runs

**Files:**
- Modify: `AutoDimensionModule/Services/TextLayout/LabelLayoutConfig.cs`
- Modify: `AutoDimensionModule/Services/TextLayout/LabelLayoutModels.cs`
- Modify: `AutoDimensionModule/Services/TextLayout/LabelClassifier.cs`
- Create: `AutoDimensionModule.Tests/LabelStackColumnTests.cs`

**Interfaces:**
- Consumes: existing `LayoutLabel`, `LabelRole`, `LabelClassifier.Classify`
- Produces: `LabelLayoutConfig.VisibleCharCount(string? valueString) → int`; `LayoutLabel.CharCount` (default 0); `LabelRole.StackGroupId` (default 0); `Classify` sets `StackGroupId > 0` only on runs of length ≥ 2

- [ ] **Step 1: Write the failing tests**

Create `AutoDimensionModule.Tests/LabelStackColumnTests.cs`:

```csharp
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelStackColumnTests
{
    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("50", 2)]
    [InlineData("250", 3)]
    public void VisibleCharCountMatchesStringLength(string? text, int count)
    {
        Assert.Equal(count, LabelLayoutConfig.VisibleCharCount(text));
    }

    [Fact]
    public void ConsecutiveSameCharCountShortsShareStackGroup()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 2),
            Short(2, 8.7, 2, charCount: 2),
            Short(3, 9.4, 3, charCount: 2),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(0, roles[0].StackGroupId);
        Assert.True(roles[1].StackGroupId > 0);
        Assert.Equal(roles[1].StackGroupId, roles[2].StackGroupId);
        Assert.Equal(roles[1].StackGroupId, roles[3].StackGroupId);
        Assert.Equal(LabelKind.InnerShort, roles[1].Kind);
        Assert.Equal(LabelKind.InnerShort, roles[2].Kind);
        Assert.Equal(LabelKind.TerminalShort, roles[3].Kind);
        Assert.Equal(AlongEscape.Negative, roles[1].Preferred);
    }

    [Fact]
    public void DifferentCharCountDoesNotShareStackGroup()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 3),
            Short(2, 8.7, 2, charCount: 2),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(0, roles[1].StackGroupId);
        Assert.Equal(0, roles[2].StackGroupId);
        Assert.Equal(AlongEscape.Negative, roles[1].Preferred);
        Assert.Equal(AlongEscape.Positive, roles[2].Preferred);
    }

    [Fact]
    public void FitSplitsSameCharCountRuns()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0, 0, charCount: 2),
            Fit(1, 8, 10),
            Short(2, 18, 2, charCount: 2),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(0, roles[0].StackGroupId);
        Assert.Equal(0, roles[2].StackGroupId);
    }

    [Fact]
    public void ZeroCharCountDoesNotFormStackGroup()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0, 0, charCount: 0),
            Short(1, 0.7, 1, charCount: 0),
            Short(2, 1.4, 2, charCount: 0),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.All(roles, role => Assert.Equal(0, role.StackGroupId));
    }

    [Fact]
    public void IsolatedShortWithCharCountHasNoStackGroup()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 12, 1, charCount: 2),
            Fit(2, 24, 10),
        ];
        Assert.Equal(0, LabelClassifier.Classify(chain)[1].StackGroupId);
    }

    private static LayoutLabel Fit(int id, double x, double length) =>
        Label(id, x, id, length, charCount: 0);

    private static LayoutLabel Short(int id, double x, int sequence, int charCount) =>
        Label(id, x, sequence, 0.7, charCount);

    private static LayoutLabel Label(int id, double x, int sequence, double length, int charCount) =>
        new(id, 0, sequence, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c", CharCount: charCount);
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run from repo root:

```powershell
dotnet test AutoDimensionModule.Tests --filter FullyQualifiedName~LabelStackColumnTests
```

Expected: FAIL — `VisibleCharCount` / `CharCount` / `StackGroupId` do not exist.

- [ ] **Step 3: Add fields and `VisibleCharCount`**

In `LabelLayoutConfig.cs` add:

```csharp
internal static int VisibleCharCount(string? valueString) =>
    string.IsNullOrEmpty(valueString) ? 0 : valueString.Length;
```

In `LabelLayoutModels.cs` change the three signatures (defaults at the end so existing constructors compile):

```csharp
internal readonly record struct TextLayoutSegment(double Length, XYZ Center, int CharCount = 0);

internal readonly record struct LabelRole(LabelKind Kind, AlongEscape Escape, AlongEscape Preferred = AlongEscape.None, int StackGroupId = 0)
{
    internal AlongEscape AlongPreference => Preferred == AlongEscape.None ? Escape : Preferred;
}

internal sealed record LayoutLabel(int Id, int ChainId, int Sequence, double Length, LabelPoint Origin, LabelPoint DefaultPosition, LabelPoint Along, LabelPoint Normal, double Width, double Height, double BottomOffset = 0, string ChainKey = "", double RowPitch = 0, double InnerAlongStep = 0, int CharCount = 0)
```

Keep `TextOffset` / `StaysInRoom` / `Pitch` / `AlongStep` on `LayoutLabel` as they are.

- [ ] **Step 4: Assign stack groups in `Classify`**

In `LabelClassifier.Classify`, after the existing `for (int pos = 0; pos < order.Length; pos++)` that fills kinds, add one walk over the same `order` that flushes a run when it breaks. Do not change `Preferred` / `Escape` / `Kind`.

```csharp
int stackGroup = 0;
int runStart = -1;
int runCount = 0;
int runChain = 0;
int runChars = 0;

void Flush()
{
    if (runCount >= 2)
    {
        stackGroup++;
        for (int offset = 0; offset < runCount; offset++)
        {
            int idx = order[runStart + offset];
            roles[idx] = roles[idx] with { StackGroupId = stackGroup };
        }
    }

    runStart = -1;
    runCount = 0;
}

for (int pos = 0; pos < order.Length; pos++)
{
    LayoutLabel label = labels[order[pos]];
    bool inRun = !IsFit(label)
        && label.CharCount >= 1
        && runCount > 0
        && label.ChainId == runChain
        && label.CharCount == runChars;
    if (inRun)
    {
        runCount++;
        continue;
    }

    Flush();
    if (!IsFit(label) && label.CharCount >= 1)
    {
        runStart = pos;
        runCount = 1;
        runChain = label.ChainId;
        runChars = label.CharCount;
    }
}

Flush();
```

Keep this immediately before `return roles;`. Sorted `order` is already chain then sequence, so adjacent `pos` on the same chain are consecutive segments.

- [ ] **Step 5: Run tests to verify they pass**

```powershell
dotnet test AutoDimensionModule.Tests --filter FullyQualifiedName~LabelStackColumnTests
```

Expected: PASS (5 classifier + 1 theory). Then:

```powershell
dotnet test AutoDimensionModule.Tests --filter FullyQualifiedName~Label
```

Expected: PASS — existing `new LabelRole(...)` equality still matches `StackGroupId = 0`.

- [ ] **Step 6: Commit** (only if the user asked to commit)

```
test: group consecutive short labels by character count
```

---

### Task 2: Follower uses locked along, higher row, same probes

**Files:**
- Modify: `AutoDimensionModule/Services/TextLayout/LabelBatchLayout.cs`
- Modify: `AutoDimensionModule.Tests/LabelStackColumnTests.cs`

**Interfaces:**
- Consumes: `LabelRole.StackGroupId`, `LabelCandidate.AlongShift` / `Side` / `Row` / `Phase`, existing `IsObstacleClear` / `IsPlacementClear`
- Produces: `PlaceLabel` — leader (no placed sibling in the group) enumerates as today; follower tries matching along/side with `Row > maxRow` first, then the rest of the same pool

- [ ] **Step 1: Write the failing placement tests**

Append to `LabelStackColumnTests`:

```csharp
    [Fact]
    public void SameCharCountShortsStackOnLockedAlong()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 2),
            Short(2, 8.7, 2, charCount: 2),
        ];
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate first = Assert.IsType<LabelCandidate>(result.Placements[1]);
        LabelCandidate second = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.Equal(first.AlongShift, second.AlongShift, 9);
        Assert.Equal(first.Side, second.Side);
        Assert.True(second.Row > first.Row);
        Assert.False(LabelGeometry.Conflicts(first, second));
    }

    [Fact]
    public void ChainEndInStackGroupDoesNotUseStaffAlongPhase()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 2),
            Short(2, 8.7, 2, charCount: 2),
            Short(3, 9.4, 3, charCount: 2),
        ];
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(result.Placements[1]);
        LabelCandidate terminal = Assert.IsType<LabelCandidate>(result.Placements[3]);
        Assert.NotEqual(0, terminal.Phase);
        Assert.Equal(leader.AlongShift, terminal.AlongShift, 9);
        Assert.Equal(leader.Side, terminal.Side);
        Assert.True(terminal.Row > result.Placements[2]!.Row);
        Assert.True(terminal.Row > leader.Row);
    }

    [Fact]
    public void IsolatedTerminalWithCharCountStillMovesAlongStaff()
    {
        LayoutLabel label = Short(0, 0, 0, charCount: 2);
        LabelLayoutResult result = Run([label]);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(0, chosen.Phase);
        Assert.True(Math.Abs(chosen.AlongShift) > 0);
    }

    [Fact]
    public void DifferentCharCountKeepsOppositeAlong()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 3),
            Short(2, 8.7, 2, charCount: 2),
            Fit(3, 18, 10),
        ];
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[1]!.AlongShift < 0);
        Assert.True(result.Placements[2]!.AlongShift > 0);
    }

    [Fact]
    public void ObstacleOnFollowerRowUsesNextRowOrFallback()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 2) with { RowPitch = 1.5 },
            Short(2, 8.7, 2, charCount: 2) with { RowPitch = 1.5 },
        ];
        LabelLayoutResult free = Run(chain);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(free.Placements[1]);
        LabelCandidate stacked = Assert.IsType<LabelCandidate>(free.Placements[2]);
        LabelBox block = stacked.Box;
        IReadOnlyList<LabelBox> empty = [];
        LabelLayoutResult blocked = LabelBatchLayout.Run(chain, [empty, empty, [block]]);
        Assert.Equal(0, blocked.UnresolvedCount);
        LabelCandidate moved = Assert.IsType<LabelCandidate>(blocked.Placements[2]);
        Assert.False(moved.Box.Intersects(block));
        Assert.True(moved.Row != stacked.Row || Math.Abs(moved.AlongShift - stacked.AlongShift) > LabelLayoutConfig.GeometryToleranceFt);
        Assert.Equal(leader.Position, blocked.Placements[1]!.Position);
    }

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels)
    {
        IReadOnlyList<LabelBox> empty = [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(empty, labels.Count).ToArray());
    }
```

- [ ] **Step 2: Run placement tests to verify they fail**

```powershell
dotnet test AutoDimensionModule.Tests --filter FullyQualifiedName~LabelStackColumnTests
```

Expected: FAIL on `SameCharCountShortsStackOnLockedAlong` (followers still take the next along step on the same row). Classifier tests from Task 1 stay green.

- [ ] **Step 3: Lock followers in `PlaceLabel`**

Replace `PlaceLabel` in `LabelBatchLayout.cs` with a single materialized pool, then two walks (matching rows first, then the rest). Extract `TryAccept` so probes stay in one place.

```csharp
    private static void PlaceLabel(Batch batch, int i, PlanXyIndex placed)
    {
        if (LabelClassifier.IsFit(batch.Labels[i]))
        {
            batch.Placements[i] = batch.Defaults[i];
            return;
        }

        var rejected = new List<LabelBox>(8);
        batch.ObstacleRejected[i] = rejected;
        LabelCandidate[] pool =
        [
            .. LabelCandidates.Enumerate(batch.Labels[i], batch.Roles[i], LabelSearchRange.All, batch.Created[i])
                .Take(LabelSearchRange.All.CandidateCap)
        ];
        if (StackLock(batch, i) is { } locked)
        {
            int maxRow = StackMaxRow(batch, batch.Roles[i].StackGroupId);
            int[] raised = new int[pool.Length];
            int raisedCount = 0;
            for (int n = 0; n < pool.Length; n++)
            {
                if (MatchesLockedAlong(pool[n], locked, maxRow))
                {
                    raised[raisedCount++] = n;
                }
            }

            Array.Sort(raised, 0, raisedCount, Comparer<int>.Create((left, right) =>
            {
                int row = pool[left].Row.CompareTo(pool[right].Row);
                return row != 0 ? row : left.CompareTo(right);
            }));

            for (int n = 0; n < raisedCount; n++)
            {
                if (TryAccept(batch, i, pool[raised[n]], placed, rejected))
                {
                    return;
                }
            }
        }

        for (int n = 0; n < pool.Length; n++)
        {
            if (TryAccept(batch, i, pool[n], placed, rejected))
            {
                return;
            }
        }
    }

    private static bool TryAccept(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed, List<LabelBox> rejected)
    {
        if (IsObstacleClear(batch, i, candidate))
        {
            if (IsPlacementClear(batch, candidate, placed))
            {
                batch.Placements[i] = candidate;
                return true;
            }

            return false;
        }

        if (rejected.Count < 8)
        {
            rejected.Add(candidate.Box);
        }

        return false;
    }
```

Helpers on `LabelBatchLayout`:

```csharp
    private static LabelCandidate? StackLock(Batch batch, int index)
    {
        int group = batch.Roles[index].StackGroupId;
        if (group == 0)
        {
            return null;
        }

        LabelCandidate? locked = null;
        int sequence = int.MaxValue;
        for (int i = 0; i < batch.Labels.Count; i++)
        {
            if (i == index
                || batch.Roles[i].StackGroupId != group
                || batch.Placements[i] is not { } placed
                || batch.Labels[i].Sequence >= sequence)
            {
                continue;
            }

            locked = placed;
            sequence = batch.Labels[i].Sequence;
        }

        return locked;
    }

    private static int StackMaxRow(Batch batch, int group)
    {
        int maxRow = int.MinValue;
        for (int i = 0; i < batch.Placements.Length; i++)
        {
            if (batch.Roles[i].StackGroupId == group && batch.Placements[i] is { } placed)
            {
                maxRow = Math.Max(maxRow, placed.Row);
            }
        }

        return maxRow;
    }

    private static bool MatchesLockedAlong(LabelCandidate candidate, LabelCandidate locked, int maxRow) =>
        candidate.Side == locked.Side
        && candidate.Row > maxRow
        && Math.Abs(candidate.AlongShift - locked.AlongShift) <= LabelLayoutConfig.GeometryToleranceFt;
```

Fallback must re-try the full pool including already-tried raised slots: `TryAccept` on a candidate that already failed stays failed (same obstacles), so a second walk of the whole pool is correct and simpler than skipping. Leader has `StackLock == null` and uses only the second walk — current order.

- [ ] **Step 4: Run tests to verify they pass**

```powershell
dotnet test AutoDimensionModule.Tests --filter FullyQualifiedName~Label
```

Expected: PASS, including `LabelAlongPreferenceTests` (those labels keep `CharCount = 0`, so they still split along).

If `ChainEndInStackGroupDoesNotUseStaffAlongPhase` fails because the last inner/terminal prefers the opposite along from the leader: keep the lock (same along as leader). Do not change classifier preference. The lock walk runs first and must win when those slots are clear.

If `ObstacleOnFollowerRowUsesNextRowOrFallback` is flaky because `stacked.Box` also hits the leader: assert only `!moved.Box.Intersects(block)` and `moved.Row > leader.Row` after the block.

- [ ] **Step 5: Commit** (only if the user asked to commit)

```
fix: stack same-count short labels on one along slot
```

---

### Task 3: Snapshot `ValueString` and docs

**Files:**
- Modify: `AutoDimensionModule/Services/DimensionTextPositions.cs`
- Modify: `AutoDimensionModule/Services/DimensionTextLayoutSession.cs` (the `new LayoutLabel(...)` in `Place`)
- Modify: `Docs/AutoDimension-TextLayout.md`
- Modify: `AutoDimensionModule/AGENTS.md` (the `Services/TextLayout/` table row)

**Interfaces:**
- Consumes: `LabelLayoutConfig.VisibleCharCount`, `TextLayoutSegment.CharCount`
- Produces: snapshot labels with `CharCount` from `ValueString`; docs describing leader/follower

- [ ] **Step 1: Read `ValueString` next to `Value`**

In `DimensionTextPositions.TryReadLayoutSegments`, add:

```csharp
    private static int ReadCharCount(Dimension dimension, DimensionSegment? segment)
    {
        try
        {
            return LabelLayoutConfig.VisibleCharCount(segment is not null ? segment.ValueString : dimension.ValueString);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return 0;
        }
    }
```

Change both `new TextLayoutSegment(...)` call sites:

```csharp
segments.Add(new TextLayoutSegment(segment.Value.Value, segmentCenter, ReadCharCount(dimension, segment)));
```

```csharp
segments.Add(new TextLayoutSegment(dimension.Value.Value, wholeCenter, ReadCharCount(dimension, segment: null)));
```

- [ ] **Step 2: Pass `CharCount` in `DimensionTextLayoutSession.Place`**

Change the `LayoutLabel` construction to named `CharCount`:

```csharp
            var label = new LayoutLabel(
                _pending.Count,
                chainId,
                sequence,
                layoutSegments[index].Length,
                new LabelPoint(origin.X, origin.Y),
                centers[index],
                alongPoint,
                new LabelPoint(normal.X, normal.Y),
                metrics.Width,
                metrics.Height,
                metrics.BottomOffset,
                chainKey,
                shifts.RowPitch,
                shifts.Along,
                layoutSegments[index].CharCount)
```

Do not size `metrics.Width` from `CharCount`.

- [ ] **Step 3: Update docs**

In `Docs/AutoDimension-TextLayout.md`, after the classification paragraph (the `Fit` / `TerminalShort` / `InnerShort` block), add:

```
Столбик: подряд короткие одной цепочки с одним `CharCount` (`ValueString.Length` ≥ 1) получают общий `StackGroupId`. Первый в greedy (после Fit, по `Sequence`) берёт слот текущим пулом. Остальные — тот же `AlongShift` и сторона, ряд выше (`1,5H`); пробы те же (рамка, препятствие, выноска–выноска). Нет места на этом вдоль — обычный перебор. `CharCount = 0` или разный count — без столбика. Ширина proxy по-прежнему 3 символа.
```

In `AutoDimensionModule/AGENTS.md`, on the `Services/TextLayout/` row, append: `Столбик подряд коротких одной цепочки с одним CharCount (лидер — текущий слот, последователь — тот же вдоль, ряд выше; те же пробы).`

- [ ] **Step 4: Run the full tes-linked suite**

```powershell
dotnet test AutoDimensionModule.Tests
```

Expected: PASS.

- [ ] **Step 5: Commit** (only if the user asked to commit)

```
fix: stack dense same-count dimension text and document it
```

---

## Self-review

| Spec | Task |
|------|------|
| Group = one chain, consecutive shorts, `CharCount ≥ 1` equal | 1 |
| Leader = current pool/ranking | 2 (`StackLock == null`) |
| Follower = same along/side, higher row, same probes, then fallback | 2 |
| Isolated terminal along staff | 2 `IsolatedTerminalWithCharCountStillMovesAlongStaff` |
| Different count / Fit split / `CharCount = 0` | 1 + 2 |
| Obstacle on follower row | 2 |
| `ValueString` → `CharCount`, proxy still 3 chars | 3 |
| Docs + AGENTS.md | 3 |
| Existing tests with default `CharCount = 0` | 1 step 5, 2 step 4 |

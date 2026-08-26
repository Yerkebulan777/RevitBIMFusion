# Dimension Text Layout Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Разместить тексты новых размерных цепочек без коллизий, по заданной ступенчатой «ёлочке», с учётом стен, колонн и существующих на виде размеров.

**Architecture:** Чистый планировщик в `AutoDimensionModule` строит общий эталонный `TextOutline`, группирует короткие сегменты, выдаёт кандидаты и фиксирует только успешные текстовые Outline. Revit-адаптер один раз использует общий снимок стен и колонн, читает существующие размерные тексты и применяет решения; правила периметра и помещений не переносятся в `RevitUtils`.

**Tech Stack:** C#, Revit API 2019–2026, net47/net48/net8.0-windows, GeometryUtils, xUnit/net8.0.

**Spec:** `Docs/superpowers/specs/2026-08-26-dimension-text-layout-design.md`

## Global Constraints

- Не изменять существующую публичную сигнатуру `DimensionTextShiftHelper.ShiftOverflowingEndTexts` и не удалять текущую логику переполнения.
- Результат `TextOutlineSizing` — один общий максимум для двух выбранных типов: образец `00000`, максимальные ширина, высота и отступы.
- Короткий сегмент: `Value < ReferenceWidth`. Максимальная непрерывная последовательность коротких сегментов образует группу; длинный сегмент разрывает группу.
- В общую коллекцию добавлять только Outline успешно размещённого нового текста. При неудаче вызвать `DimensionSegment.ResetTextPosition()` для цепочки либо `Dimension.ResetTextPosition()` для одиночного размера, записать `no-space` и не добавлять Outline.
- Обрабатывать тексты строго последовательно: поиск кандидата → запись в Revit → немедленное добавление Outline в общую коллекцию → поиск следующего текста. Не рассчитывать позиции всей цепочки заранее.
- Перед проверкой каждой цепочки фильтровать препятствия ориентированной областью вокруг размерной линии: 1500 мм за обоими концами вдоль оси и 3000 мм в каждую сторону поперёк. Перед каждым текстом повторно отбирать из общей коллекции уже размещённые текстовые Outline, попавшие в эту область.
- Колонна участвует всегда. Стена участвует только при строгой параллельности или перпендикулярности хотя бы одной её тесселированной оси размерной линии; диагональная стена игнорируется.
- Контекст `Perimeter` сдвигает рядовой короткий текст наружу, контекст `Room` — внутрь помещения. Концевые сегменты всей цепочки двигаются только вдоль оси наружу и не переходят к поперечным попыткам.
- Поддержать Revit 2019: `DIM_LEADER` должен быть установлен до записи `TextPosition`; `Dimension.HasLeader` — только под `#if !REVIT2019`.
- Снимок стен и колонн строится один раз после `Room Bounding` и используется и `RoomBoundaryElementProbe`, и layout-сеансом. Не добавлять второй `FilteredElementCollector` по этим категориям.
- До редактирования каждого существующего символа повторно выполнить GitNexus impact-анализ. Ранее обнаружен высокий риск у `ShiftOverflowingEndTexts` и `PerimeterContourOffset.Apply`: по одному прямому вызывающему, один процесс AutoDimension, три затронутых модуля. При HIGH/CRITICAL остановиться и сообщить пользователю до изменения.
- Коммиты не создавать без отдельного запроса пользователя. Перед возможным коммитом выполнить GitNexus `detect_changes({ scope: "all", base_ref: "master" })`.

---

### Task 1: Ввести чистую геометрию TextOutline и её тесты

**Files:**

- Create: `AutoDimensionModule/Services/DimensionTextOutline.cs`
- Create: `AutoDimensionModule.Tests/DimensionTextOutlineTests.cs`
- Modify: `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`

**Interfaces:**

- Produces: `TextOutlineSizing(double Width, double Height)`.
- Produces: `PlanElementOutline(TopologyPoint Min, TopologyPoint Max)`.
- Produces: `TextOutline(TopologyPoint Center, TopologyPoint Along, double Width, double Height)` with `Intersects(TextOutline)` and `Intersects(PlanElementOutline)`.
- Produces: `DimensionTextSearchArea(TopologyPoint Center, TopologyPoint Along, double AlongLength, double PerpendicularLength)` with the same two intersection checks.
- Consumes: `GeometryUtils.TopologyPoint` only; must not reference Revit API.

- [ ] **Step 1: Add the source link and a failing collision test suite**

Add the link to `AutoDimensionModule.Tests.csproj`:

```xml
<Compile Include="..\AutoDimensionModule\Services\DimensionTextOutline.cs" Link="Services\DimensionTextOutline.cs" />
```

Create `DimensionTextOutlineTests.cs` with these cases:

```csharp
[Fact]
public void TouchingTextOutlinesCollide()
{
    var left = new TextOutline(new TopologyPoint(0, 0), new TopologyPoint(1, 0), 10, 4);
    var right = new TextOutline(new TopologyPoint(10, 0), new TopologyPoint(1, 0), 10, 4);

    Assert.True(left.Intersects(right));
}

[Fact]
public void SeparateTextOutlinesDoNotCollide()
{
    var first = new TextOutline(new TopologyPoint(0, 0), new TopologyPoint(1, 0), 10, 4);
    var second = new TextOutline(new TopologyPoint(10.001, 0), new TopologyPoint(1, 0), 10, 4);

    Assert.False(first.Intersects(second));
}

[Fact]
public void RotatedTextOutlineCollidesWithAxisAlignedColumnOutline()
{
    var text = new TextOutline(new TopologyPoint(0, 0), new TopologyPoint(1, 1), 8, 4);
    var column = new PlanElementOutline(new TopologyPoint(2, -1), new TopologyPoint(4, 1));

    Assert.True(text.Intersects(column));
}

[Fact]
public void SearchAreaExtendsLineByOneAndHalfMetersAlongAndThreeMetersAcross()
{
    var area = DimensionTextSearchArea.FromLine(
        new TopologyPoint(0, 0), new TopologyPoint(10, 0),
        alongMargin: 1.5, perpendicularMargin: 3);

    Assert.True(area.Intersects(new PlanElementOutline(new TopologyPoint(-1.6, 0), new TopologyPoint(-1.5, 0.1))));
    Assert.True(area.Intersects(new PlanElementOutline(new TopologyPoint(5, 2.9), new TopologyPoint(5.1, 3))));
    Assert.False(area.Intersects(new PlanElementOutline(new TopologyPoint(5, 3.001), new TopologyPoint(5.1, 3.1))));
}
```

- [ ] **Step 2: Run the focused suite and verify compilation fails**

Run:

```powershell
dotnet test ..\AutoDimensionModule.Tests --filter FullyQualifiedName~DimensionTextOutlineTests
```

Expected: FAIL because `TextOutline`, `TextOutlineSizing`, and `PlanElementOutline` do not exist.

- [ ] **Step 3: Implement oriented text rectangles and SAT collision checks**

Implement `TextOutline` as an oriented rectangle: normalize `Along`, derive the planar perpendicular `(-Along.Y, Along.X)`, compute four corners with `Width / 2` and `Height / 2`, and apply the separating-axis test.

Use exactly these axes:

```csharp
private static bool OverlapsOnAxis(IReadOnlyList<TopologyPoint> first, IReadOnlyList<TopologyPoint> second, TopologyPoint axis)
{
    double firstMin = double.PositiveInfinity;
    double firstMax = double.NegativeInfinity;
    double secondMin = double.PositiveInfinity;
    double secondMax = double.NegativeInfinity;

    foreach (TopologyPoint point in first)
    {
        double projection = point.Dot(axis);
        firstMin = Math.Min(firstMin, projection);
        firstMax = Math.Max(firstMax, projection);
    }

    foreach (TopologyPoint point in second)
    {
        double projection = point.Dot(axis);
        secondMin = Math.Min(secondMin, projection);
        secondMax = Math.Max(secondMax, projection);
    }

    return firstMax >= secondMin && secondMax >= firstMin;
}
```

For text/text test the two axes of both rectangles; for text/element test use the two text axes plus world X and Y. Return collision on boundary contact.

- [ ] **Step 4: Run the focused suite**

Run:

```powershell
dotnet test ..\AutoDimensionModule.Tests --filter FullyQualifiedName~DimensionTextOutlineTests
```

Expected: PASS.

### Task 2: Реализовать чистый планировщик групп и кандидатов

**Files:**

- Create: `AutoDimensionModule/Services/DimensionTextLayoutPlanner.cs`
- Create: `AutoDimensionModule.Tests/DimensionTextLayoutPlannerTests.cs`
- Modify: `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`

**Interfaces:**

- Produces: `DimensionTextChainKind { Perimeter, Room }`.
- Produces: `DimensionTextLayoutSegment(int Index, double Length, TopologyPoint Center)`.
- Produces: `DimensionTextLayoutLine(TopologyPoint Along, TopologyPoint Perpendicular, DimensionTextChainKind Kind, IReadOnlyList<DimensionTextLayoutSegment> Segments)`.
- Produces: `DimensionTextLayoutTarget(int SegmentIndex, bool IsTerminal, bool IsShort, int GroupSize, int RankFromEdge, int AlongSign)`.
- Produces: `DimensionTextLayoutDecision(int SegmentIndex, bool IsPlaced, TopologyPoint Position, TextOutline Outline, bool RequiresLeader, int ParallelAttempts, int PerpendicularAttempts)`; `Outline` is read only when `IsPlaced` is true.
- Produces: `DimensionTextLayoutPlanner.CreateTargets(line, sizing)` returning the required application order.
- Produces: `DimensionTextLayoutPlanner.TryPlace(line, target, sizing, elementObstacles, textObstacles)` returning one decision for exactly one text.
- Consumes: `TextOutline` and `PlanElementOutline` only; it remains free of Revit API.

- [ ] **Step 1: Link the pure planner and write failing policy tests**

Add:

```xml
<Compile Include="..\AutoDimensionModule\Services\DimensionTextLayoutPlanner.cs" Link="Services\DimensionTextLayoutPlanner.cs" />
```

Add these tests to `DimensionTextLayoutPlannerTests.cs`:

```csharp
[Fact]
public void FiveShortSegmentsAreAppliedFromBothGroupEdgesTowardCenter()
{
    IReadOnlyList<int> order = DimensionTextLayoutPlanner.GroupOrder(5);

    Assert.Equal(new[] { 0, 4, 1, 3, 2 }, order);
}

[Fact]
public void GroupOfFiveUsesFiveFourAndThreeParallelSteps()
{
    Assert.Equal(5, DimensionTextLayoutPlanner.ParallelStepCount(groupSize: 5, rankFromEdge: 1));
    Assert.Equal(4, DimensionTextLayoutPlanner.ParallelStepCount(groupSize: 5, rankFromEdge: 2));
    Assert.Equal(3, DimensionTextLayoutPlanner.ParallelStepCount(groupSize: 5, rankFromEdge: 3));
}

[Fact]
public void PerpendicularRetriesAlternateAndGrow()
{
    Assert.Equal(new[] { 1, -2, 3, -4, 5 }, DimensionTextLayoutPlanner.PerpendicularRetryMultipliers());
}
```

Also cover these behaviours with explicit `Assert` values:

- short run `[short, short, long, short]` becomes groups `[0,1]` and `[3]`;
- a room row uses its supplied inward perpendicular, while a perimeter row uses supplied outward perpendicular;
- a terminal chain segment has no candidate with non-zero perpendicular delta;
- a long segment with a free default position yields that position unchanged;
- a long segment blocked at default tries `+1`, `+2`, `+3` reference widths along the canonical axis before perpendicular retries;
- an unsuccessful decision has `IsPlaced == false`; the planner itself never changes the supplied text-obstacle collection.
- a second call with the first successful decision’s Outline in `textObstacles` rejects an otherwise identical colliding candidate.

- [ ] **Step 2: Run the focused test suite and confirm it fails**

Run:

```powershell
dotnet test ..\AutoDimensionModule.Tests --filter FullyQualifiedName~DimensionTextLayoutPlannerTests
```

Expected: FAIL because the planner symbols do not exist.

- [ ] **Step 3: Implement group discovery, order, and base offsets**

Use a maximal contiguous run of `Length < sizing.Width` for each short group. `GroupOrder` must alternate its two edges and end at the center:

```csharp
internal static IReadOnlyList<int> GroupOrder(int groupSize)
{
    var order = new List<int>(groupSize);
    int left = 0;
    int right = groupSize - 1;

    while (left <= right)
    {
        order.Add(left++);
        if (left <= right)
        {
            order.Add(right--);
        }
    }

    return order;
}
```

For a group member with `rankFromEdge` starting at one, calculate:

```csharp
double parallel = (groupSize - rankFromEdge + 1) * sizing.Width;
double perpendicular = rankFromEdge * sizing.Height;
```

For the central member of an odd group, choose the along sign from the member’s projection relative to the full-chain centre; zero selects the positive canonical axis. Canonical horizontal direction is left-to-right, so this fallback is right.

- [ ] **Step 4: Implement one-target collision search without mutable state**

`CreateTargets` computes all group roles and the required edge-to-centre order but does not check collisions. For each target, `TryPlace` tests candidates against the supplied element and text obstacles. Use these candidate sequences:

```text
ordinary short: base; base + 1W, base + 2W, base + 3W along;
then base + 3W along + (+1H, -2H, +3H, -4H, +5H) perpendicular.

terminal short: base; base + 1W, base + 2W, base + 3W outward along only.

long: default; default + 1W, default + 2W, default + 3W along;
then default + 3W along + (+1H, -2H, +3H, -4H, +5H) perpendicular.
```

The sign of the base perpendicular is outward for `Perimeter` and inward for `Room`. A candidate with any non-zero perpendicular delta has `RequiresLeader == true`. Return the first collision-free candidate with its Outline; do not mutate any obstacle list. If none exists, return one decision with `IsPlaced == false`.

- [ ] **Step 5: Verify all pure layout tests**

Run:

```powershell
dotnet test ..\AutoDimensionModule.Tests --filter "FullyQualifiedName~DimensionTextOutlineTests|FullyQualifiedName~DimensionTextLayoutPlannerTests"
```

Expected: PASS.

### Task 3: Extract and reuse the visible wall/column snapshot

**Files:**

- Create: `AutoDimensionModule/Services/PlanHostSnapshot.cs`
- Create: `AutoDimensionModule/Services/PlanHostObstaclePolicy.cs`
- Modify: `AutoDimensionModule/Services/RoomBoundaryElementProbe.cs`
- Modify: `AutoDimensionModule/Services/RoomBoundaryCollector.cs`
- Create: `AutoDimensionModule.Tests/PlanHostObstaclePolicyTests.cs`
- Modify: `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`

**Interfaces:**

- Produces: `PlanHostSnapshot.Collect(ViewPlan view)`.
- Produces: `PlanHostSnapshot.CollectObstacles(TopologyPoint dimensionDirection, DimensionTextSearchArea searchArea)` returning nearby `PlanElementOutline` values.
- Consumes: `RoomBoundaryElementProbe.Probe(PlanHostSnapshot snapshot, ViewPlan view)`.
- Produces: pure `PlanHostObstaclePolicy.IncludesWall(TopologyPoint dimensionDirection, TopologyPoint wallDirection)`.

- [ ] **Step 1: Run required impact analyses before touching the shared probe**

Run GitNexus:

```text
impact({ repo: "RevitBIMFusion", target: "Probe", file_path: "AutoDimensionModule/Services/RoomBoundaryElementProbe.cs", kind: "Class", direction: "upstream", summaryOnly: true })
impact({ repo: "RevitBIMFusion", target: "CollectBoundaryLines", file_path: "AutoDimensionModule/Services/RoomBoundaryCollector.cs", kind: "Method", direction: "upstream", summaryOnly: true })
```

Expected: inspect the direct callers before editing. If either response is HIGH or CRITICAL, stop and notify the user; do not edit the symbols.

- [ ] **Step 2: Write failing orientation tests**

Link the pure policy source and add:

```csharp
[Theory]
[InlineData(1, 0, 1, 0, true)]
[InlineData(1, 0, 0, 1, true)]
[InlineData(1, 0, 1, 1, false)]
public void WallParticipatesOnlyWhenParallelOrPerpendicular(
    double dimensionX, double dimensionY, double wallX, double wallY, bool expected)
{
    bool included = PlanHostObstaclePolicy.IncludesWall(
        new TopologyPoint(dimensionX, dimensionY),
        new TopologyPoint(wallX, wallY));

    Assert.Equal(expected, included);
}
```

- [ ] **Step 3: Introduce the snapshot without a second host collector**

Move the existing candidate data from `RoomBoundaryElementProbe` into `PlanHostSnapshot`: element ID, `BoundingBoxXYZ`, tesselated wall axes, location curve and location point. Keep the existing category filter exactly to `OST_Walls` and `OST_StructuralColumns` and preserve the single construction after `Room Bounding`.

`RoomBoundaryElementProbe.Probe` must receive the snapshot and retain its current `Resolve` behaviour. `RoomBoundaryCollector.CollectBoundaryLines` receives the same snapshot instead of constructing `new RoomBoundaryElementProbe.Probe(view)` internally.

In `PlanHostObstaclePolicy`, normalize both vectors and compare the two primitive values to the layout contract’s strict tolerance `1e-9`:

```csharp
private const double OrientationTolerance = 1e-9;

internal static bool IncludesWall(TopologyPoint dimensionDirection, TopologyPoint wallDirection)
{
    TopologyPoint dimension = dimensionDirection.Normalize();
    TopologyPoint wall = wallDirection.Normalize();
    return Math.Abs(dimension.Cross(wall)) < OrientationTolerance
        || Math.Abs(dimension.Dot(wall)) < OrientationTolerance;
}
```

In `CollectObstacles`, always yield a column’s XY bounds only when they intersect `searchArea`. Yield a wall’s XY bounds only when `IncludesWall` returns true and they intersect `searchArea`. Each `BoundingBoxXYZ` becomes a `PlanElementOutline` from `(Min.X, Min.Y)` through `(Max.X, Max.Y)`.

- [ ] **Step 4: Verify the pure filter and baseline room-boundary suite**

Run:

```powershell
dotnet test ..\AutoDimensionModule.Tests --filter "FullyQualifiedName~PlanHostObstaclePolicyTests|FullyQualifiedName~RoomBoundaryPlanProbeTests"
```

Expected: PASS. A diagonal wall is excluded; room boundary probing retains its existing results.

### Task 4: Measure one enlarged five-character text outline

**Files:**

- Modify: `AutoDimensionModule/Services/DimensionTextShiftSizing.cs`
- Modify: `AutoDimensionModule/Services/DimensionTextWidthMeasurer.cs`
- Modify: `AutoDimensionModule.Tests/DimensionTextShiftSizingTests.cs`

**Interfaces:**

- Produces: `DimensionTextShiftSizing.TextHeightFt`.
- Produces: `DimensionTextWidthMeasurer.MeasureReferenceOutline()` returning `TextOutlineSizing`.
- Consumes: the two existing `DimensionTextWidthStyle` entries created from the selected horizontal and vertical dimension types.

- [ ] **Step 1: Write a failing height-and-margin test**

Add to `DimensionTextShiftSizingTests.cs`:

```csharp
[Fact]
public void TextHeightUsesTextSizeAndBothMargins()
{
    var sizing = new DimensionTextShiftSizing(CharacterWidthFt: 0.065, ClearanceFt: 0.02);

    Assert.Equal(0.14, sizing.TextHeightFt, precision: 9);
}
```

- [ ] **Step 2: Implement height from the existing font aspect and retain width compatibility**

Add:

```csharp
internal double TextHeightFt => (CharacterWidthFt / FontAspectRatio) + (ClearanceFt * 2);
```

Do not alter `MeasureWidth`; it remains the fallback for the preserved legacy helper.

- [ ] **Step 3: Add a lazy common reference measurement**

In `DimensionTextWidthMeasurer`, add `FiveDigitSample = "00000"` and `MeasureReferenceOutline()`. For every distinct selected type, call the existing temporary-`TextNote` path with the five-character sample, add `ClearanceFt * 2`, and take the maximum. The reference height is the maximum `style.Sizing.TextHeightFt`. If a temporary note cannot be measured, use `style.Sizing.MeasureWidth(FiveDigitSample)` for that type.

The result must be cached after the first call; it is shared by all chains and must not average the two types.

- [ ] **Step 4: Run the focused sizing tests**

Run:

```powershell
dotnet test ..\AutoDimensionModule.Tests --filter FullyQualifiedName~DimensionTextShiftSizingTests
```

Expected: PASS.

### Task 5: Preserve the perimeter outward normal and pass both layout contexts

**Files:**

- Modify: `AutoDimensionModule/Services/PerimeterContour.cs`
- Modify: `AutoDimensionModule/Services/PerimeterContourOffset.cs`
- Modify: `AutoDimensionModule/Core/PlanDimensionCoordinator.cs`
- Modify: `AutoDimensionModule/Services/DimensionPlacer.cs`
- Create: `AutoDimensionModule/Services/DimensionTextLayoutContext.cs`
- Create: `AutoDimensionModule/Services/DimensionPlacementRequest.cs`
- Modify: `AutoDimensionModule.Tests/DimensionPlacerTests.cs`

**Interfaces:**

- Produces: `PerimeterContour.ContourLine.OutwardNormal`.
- Produces: `DimensionTextLayoutContext(XYZ Along, XYZ Perpendicular, DimensionTextChainKind Kind)`.
- Produces: `DimensionPlacementRequest(Line Line, IReadOnlyList<long> Ids, DimensionType Type, DimensionTextLayoutContext Layout)`.
- Changes: `DimensionPlacementLine` no longer carries `DimensionTextShiftSizing`; it keeps only direction, length and source index used by `DimensionPlacer.Plan`.

- [ ] **Step 1: Run impact analysis for the high-risk perimeter symbol**

Run:

```text
impact({ repo: "RevitBIMFusion", target: "Apply", file_path: "AutoDimensionModule/Services/PerimeterContourOffset.cs", kind: "Method", direction: "upstream", summaryOnly: true })
```

Expected: HIGH with one direct caller and the AutoDimension command process. Report this to the user before editing, then limit the change to recording the already-calculated outer side.

- [ ] **Step 2: Persist the already-resolved outer direction**

Add an init-only `XYZ OutwardNormal` property to `ContourLine`. Refactor `PerimeterContourOffset.Apply` so the same flood-grid/centroid decision that selects `signedDistance` also returns a unit outward normal. Store it on every returned offset line, including the fallback when `CreateOffset` cannot create a curve. Do not recompute the side later in the coordinator.

- [ ] **Step 3: Carry explicit layout data instead of extending positional tuples**

Create `DimensionPlacementRequest` and use it instead of the current four-element payload tuple. In the perimeter loop construct:

```csharp
new DimensionTextLayoutContext(
    contourLine.Geometry.Direction,
    contourLine.OutwardNormal,
    DimensionTextChainKind.Perimeter)
```

In the room loop construct:

```csharp
new DimensionTextLayoutContext(
    dimLine.Direction,
    TopologyXyz.ToXyz(roomLine.Perpendicular),
    DimensionTextChainKind.Room)
```

Remove `Sizing` from `DimensionPlacementLine` and update its tests’ helper factory accordingly. The placement order itself must remain perimeter, horizontal rooms, vertical rooms, each by descending length.

- [ ] **Step 4: Run placement-order tests**

Run:

```powershell
dotnet test ..\AutoDimensionModule.Tests --filter FullyQualifiedName~DimensionPlacerTests
```

Expected: PASS with the same source-index orders as before.

### Task 6: Add the Revit layout session and safe text apply/reset API

**Files:**

- Create: `AutoDimensionModule/Services/DimensionTextLayoutSession.cs`
- Modify: `AutoDimensionModule/Services/DimensionCreator.cs`
- Modify: `RevitUtils/Helpers/DimensionTextShiftHelper.cs`

**Interfaces:**

- Produces: `DimensionTextLayoutSession(View view, TextOutlineSizing sizing, PlanHostSnapshot hosts, ILogger? logger)`.
- Produces: `DimensionTextLayoutSession.Place(Dimension dimension, DimensionTextLayoutContext context)`.
- Produces: `DimensionTextShiftHelper.TrySetTextPosition(Dimension dimension, DimensionSegment? segment, XYZ position, bool requiresLeader, ILogger? logger)`.
- Produces: `DimensionTextShiftHelper.TryResetTextPosition(Dimension dimension, DimensionSegment? segment, ILogger? logger)`.
- Changes: `DimensionCreator` takes one `DimensionTextLayoutSession` and calls it only after `PlanLineDimensioner.TryCreate` succeeds.

- [ ] **Step 1: Run impact analysis for the shared text helper and creator**

Run:

```text
impact({ repo: "RevitBIMFusion", target: "ShiftOverflowingEndTexts", file_path: "RevitUtils/Helpers/DimensionTextShiftHelper.cs", kind: "Method", direction: "upstream", summaryOnly: true })
impact({ repo: "RevitBIMFusion", target: "Place", file_path: "AutoDimensionModule/Services/DimensionCreator.cs", kind: "Method", direction: "upstream", summaryOnly: true })
```

Expected: the first is HIGH and must be reported before editing; preserve its signature and implementation. Inspect the creator’s direct coordinator call before changing its constructor.

- [ ] **Step 2: Add narrow helper methods without changing legacy behaviour**

Implement `TrySetTextPosition` in `DimensionTextShiftHelper` as the sole writer for the new session. When `requiresLeader` is true, invoke the existing `EnableOffLineText` before assigning `segment.TextPosition` or `dimension.TextPosition`; compile `HasLeader` only when `!REVIT2019`. Catch only non-fatal exceptions, log the dimension ID and return `false`.

`TryResetTextPosition` must call:

```csharp
if (segment is not null)
{
    segment.ResetTextPosition();
}
else
{
    dimension.ResetTextPosition();
}
```

It must log and return `false` on a non-fatal API failure. Do not use a saved `TextPosition` anywhere.

- [ ] **Step 3: Build the session’s initial obstacle collection**

In the constructor, enumerate `Dimension` elements from the active view once. For each existing dimension, enumerate `Dimension.Segments`; for a single-segment dimension use the dimension itself. Read its current `TextPosition` only when the API reports it adjustable. Represent a linear dimension with a `TextOutline` oriented by `dimension.Curve.Direction`; when no linear curve is available, create a world-X-oriented reference outline centred at its text position. Skip only targets whose text position is unavailable, with a debug log containing the element ID.

Store these text outlines in `_placedTextOutlines`. For each newly created chain, build one `DimensionTextSearchArea` around its dimension line with `UnitManager.MmToFoot(1500)` along margin and `UnitManager.MmToFoot(3000)` perpendicular margin. Get static wall/column obstacles once from `PlanHostSnapshot.CollectObstacles(context.Along, searchArea)`, not from a new collector.

- [ ] **Step 4: Apply pure decisions one text at a time**

`Place` builds the pure line from the newly created `Dimension` and its current segment centres, calls `DimensionTextLayoutPlanner.CreateTargets`, and processes targets in that order. Immediately before each target, filter `_placedTextOutlines` through the chain’s `searchArea`, then call `TryPlace` with that fresh text collection and the chain’s nearby static obstacles:

```csharp
foreach (DimensionTextLayoutTarget target in DimensionTextLayoutPlanner.CreateTargets(line, sizing))
{
    IReadOnlyList<TextOutline> nearbyTexts = _placedTextOutlines
        .Where(searchArea.Intersects)
        .ToList();
    DimensionTextLayoutDecision decision = DimensionTextLayoutPlanner.TryPlace(
        line, target, sizing, nearbyElementObstacles, nearbyTexts);

if (decision.IsPlaced)
{
    if (DimensionTextShiftHelper.TrySetTextPosition(dimension, segment, ToXyz(decision.Position), decision.RequiresLeader, logger))
    {
        _placedTextOutlines.Add(decision.Outline);
    }
}
else
{
    _ = DimensionTextShiftHelper.TryResetTextPosition(dimension, segment, logger);
    logger?.LogWarning(
        "dimensions text no-space: dimension {DimensionId}, segment {SegmentIndex}, parallel {ParallelAttempts}, perpendicular {PerpendicularAttempts}",
        dimension.Id, decision.SegmentIndex, decision.ParallelAttempts, decision.PerpendicularAttempts);
}
}
```

`decision.Outline` is populated only for `IsPlaced == true`; add it immediately after the successful Revit write and before the next target. Do not add an outline after reset even if reset succeeds.

- [ ] **Step 5: Replace the creator’s current helper call**

Replace the `_measurer` dependency and the `ShiftOverflowingEndTexts` call with the layout session. Keep `PlanLineDimensioner.TryCreate` unchanged and return the created `Dimension` after `session.Place`. A failed layout operation must not delete the dimension.

### Task 7: Construct one shared session in the coordinator

**Files:**

- Modify: `AutoDimensionModule/Core/PlanDimensionCoordinator.cs`
- Modify: `AutoDimensionModule/Services/RoomBoundaryCollector.cs`
- Modify: `AutoDimensionModule/Services/RoomBoundaryElementProbe.cs`

**Interfaces:**

- Produces: a private coordinator result that carries `List<RoomLine>` and the `PlanHostSnapshot` created after the Room Bounding transaction.
- Consumes: `DimensionTextWidthMeasurer.MeasureReferenceOutline()`, `DimensionTextLayoutSession`, `DimensionPlacementRequest`, and `DimensionTextLayoutContext`.

- [ ] **Step 1: Run impact analysis for coordinator orchestration**

Run:

```text
impact({ repo: "RevitBIMFusion", target: "Execute", file_path: "AutoDimensionModule/Core/PlanDimensionCoordinator.cs", kind: "Method", direction: "upstream", summaryOnly: true })
impact({ repo: "RevitBIMFusion", target: "CollectBoundaryLines", file_path: "AutoDimensionModule/Services/RoomBoundaryCollector.cs", kind: "Method", direction: "upstream", summaryOnly: true })
```

Expected: review the one command caller and all room-boundary callers. Stop for HIGH/CRITICAL and notify the user before edits.

- [ ] **Step 2: Create the host snapshot at the only valid lifecycle point**

After the Room Bounding transaction commits and before `CollectRoomBoundaries`, call `PlanHostSnapshot.Collect(view)`. Pass this snapshot to `RoomBoundaryCollector.CollectBoundaryLines` and retain it in the private result returned to `Execute`. This preserves the room collector’s current single cached probe and makes the same data available in the later Auto Dimension transaction.

- [ ] **Step 3: Measure once and initialize before the first new dimension**

Inside the existing `"Auto Dimension"` transaction, before `DimensionCreator` is constructed, call:

```csharp
TextOutlineSizing outlineSizing = textWidthMeasurer.MeasureReferenceOutline();
var layout = new DimensionTextLayoutSession(view, outlineSizing, roomCollection.HostSnapshot, log.Logger);
var creator = new DimensionCreator(view, layout, log.Logger);
```

The measurement’s `SubTransaction` remains inside the outer transaction. The layout constructor runs before any new dimensions exist, so its initial text obstacles are exactly the pre-existing view dimensions.

- [ ] **Step 4: Submit each ordered request with its context**

Keep `DimensionPlacer.Plan` as the only source of chain order. For every returned placement, load its `DimensionPlacementRequest` and call `creator.Place(request.Line, request.Ids, request.Type, request.Layout)`. Do not invoke `ShiftOverflowingEndTexts` from AutoDimension after this task.

### Task 8: Document, validate, and manually verify the new behaviour

**Files:**

- Modify: `AutoDimensionModule/AGENTS.md`
- Modify: `Docs/AutoDimension.md`
- Modify: `Docs/superpowers/specs/2026-08-26-dimension-text-layout-design.md` only if implementation reveals an approved behaviour mismatch.

- [ ] **Step 1: Update the module contract documentation**

In `AutoDimensionModule/AGENTS.md` and `Docs/AutoDimension.md`, replace the old active description of `DimensionTextShiftHelper` usage with these facts:

- one shared `00000` reference outline is the short/long threshold and both layout steps;
- obstacle set consists of visible columns, orientation-filtered walls, existing dimension texts and successful newly placed texts;
- broad filtering uses 1500 мм along the dimension line and 3000 мм perpendicular to it, while final collision is exact by Outline;
- short groups use edge-to-centre «ёлочка»; perimeter moves outward and rooms inward;
- any `no-space` invokes `ResetTextPosition`, logs a warning and does not reserve an outline;
- `DIM_LEADER` / version-specific `HasLeader` precede every off-line text write.

- [ ] **Step 2: Run all automated tests**

Run:

```powershell
dotnet test ..\AutoDimensionModule.Tests
```

Expected: PASS with zero failed tests.

- [ ] **Step 3: Build the deployed Revit 2023 host**

Run from repository root:

```powershell
dotnet build RevitBIMFusion\RevitBIMFusion.csproj -c "Debug.R23"
```

Expected: `Build succeeded` with no new warnings or errors from `RevitUtils` or `AutoDimensionModule`.

- [ ] **Step 4: Inspect changed execution scope and static formatting**

Run:

```text
detect_changes({ repo: "RevitBIMFusion", scope: "all", base_ref: "master" })
```

Then run:

```powershell
git diff --check
git status --short
```

Expected: only the text-layout, reused host-snapshot, documentation, and test paths are changed; no whitespace errors.

- [ ] **Step 5: Perform manual Revit 2023 scenarios**

Verify each scenario on an active Floor Plan after deploying the host build:

1. A perimeter chain with five adjacent short segments forms a symmetric outward «ёлочка».
2. A room chain with five adjacent short segments forms the same pattern inward.
3. A first or last segment of a chain never moves perpendicular to the dimension line.
4. A long text stays at its default position until it collides, then makes along-axis attempts before perpendicular attempts.
5. A diagonal wall does not move or block a horizontal/vertical dimension text; a parallel and a perpendicular wall do.
6. An existing dimension text blocks a newly created one.
7. A text with no free candidate is reset by Revit, logs `dimensions text no-space`, and does not block a later new text.
8. A wall or existing dimension text outside the 1500/3000 мм search area does not enter the chain’s candidate collection.

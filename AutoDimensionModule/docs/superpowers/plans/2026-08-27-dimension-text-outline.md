# Dimension Text Outline Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Draw the green dimension-text debug outline around Revit's displayed glyph instead of its `TextPosition` drag point.

**Architecture:** Keep the planner's conservative `000` envelope and collision behaviour unchanged. After Revit accepts a text position, derive the displayed glyph centre from the confirmed drag point, the curve-side normal, and the selected type's `TEXT_SIZE` and `TEXT_DIST_TO_LINE` parameters; store only that corrected outline in `PlacedOutlines` for debug drawing.

**Tech Stack:** C#, Autodesk Revit API 2019–2026, xUnit, .NET 8 test project.

## Global Constraints

- Build-compatible with `net47`, `net48`, and `net8.0-windows`; tests stay single-target `net8.0`.
- Use `BuiltInParameter.TEXT_SIZE` and `BuiltInParameter.TEXT_DIST_TO_LINE`, never localized parameter names.
- Do not alter the text-placement candidates, collision reservations, leaders, or generated dimensions.
- Before modifying a symbol, run GitNexus upstream impact analysis and report its callers, processes, and risk.
- All explanatory code comments are Russian; do not add comments that restate identifiers.

---

### Task 1: Add pure glyph-centre geometry

**Files:**
- Modify: `Services/DimensionTextOutline.cs:31-47`
- Test: `../AutoDimensionModule.Tests/DimensionTextOutlineTests.cs:22-37`

**Interfaces:**
- Consumes: `TopologyPoint`, `TextOutline.Perpendicular`, and `TextOutline.WithCenter(TopologyPoint)`.
- Produces: `TextOutline WithGlyphCenter(TopologyPoint dragPoint, TopologyPoint normal, double offset)` for the Revit layout session.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact]
public void GlyphCenterMovesFromDragPointAlongTheConfirmedNormal()
{
    var outline = new TextOutline(new TopologyPoint(0, 0), new TopologyPoint(1, 0), 8, 4);

    TextOutline actual = outline.WithGlyphCenter(
        new TopologyPoint(10, 20), new TopologyPoint(0, -2), 7);

    Assert.Equal(new TopologyPoint(10, 13), actual.Center);
    Assert.Equal(8, actual.Width);
    Assert.Equal(4, actual.Height);
}

[Fact]
public void GlyphCenterUsesOutlinePerpendicularWhenCurveNormalIsZero()
{
    var outline = new TextOutline(new TopologyPoint(0, 0), new TopologyPoint(1, 0), 8, 4);

    TextOutline actual = outline.WithGlyphCenter(
        new TopologyPoint(10, 20), default, 7);

    Assert.Equal(new TopologyPoint(10, 27), actual.Center);
}
```

- [ ] **Step 2: Run the focused test to verify it fails**

Run: `dotnet test ../AutoDimensionModule.Tests --filter "FullyQualifiedName~DimensionTextOutlineTests.GlyphCenter"`

Expected: FAIL because `TextOutline.WithGlyphCenter` does not exist.

- [ ] **Step 3: Add the minimal pure implementation**

```csharp
internal TextOutline WithGlyphCenter(TopologyPoint dragPoint, TopologyPoint normal, double offset)
{
    TopologyPoint direction = normal.IsZeroLength() ? Perpendicular : normal.Normalize();
    return WithCenter(dragPoint + (direction * offset));
}
```

- [ ] **Step 4: Run the focused test to verify it passes**

Run: `dotnet test ../AutoDimensionModule.Tests --filter "FullyQualifiedName~DimensionTextOutlineTests.GlyphCenter"`

Expected: PASS with 2 tests.

- [ ] **Step 5: Commit the pure geometry**

```bash
git add AutoDimensionModule/Services/DimensionTextOutline.cs AutoDimensionModule.Tests/DimensionTextOutlineTests.cs
git commit -m "Correct dimension text outline centre"
```

### Task 2: Convert Revit drag point to the displayed text centre

**Files:**
- Modify: `Services/DimensionTextOutline.cs:5`
- Modify: `Services/DimensionTextWidthMeasurer.cs:33-36`
- Modify: `Services/DimensionTextLayoutSession.cs:8-113`
- Modify: `Core/PlanDimensionCoordinator.cs:99`
- Test: `../AutoDimensionModule.Tests/DimensionTextOutlineTests.cs:22-37`
- Modify: `AGENTS.md:24`

**Interfaces:**
- Consumes: `TextOutline.WithGlyphCenter`, confirmed `Dimension.TextPosition`, `Dimension.Curve`, and the selected `DimensionType` parameters.
- Produces: corrected `DimensionTextLayoutSession.PlacedOutlines` consumed unchanged by `DimensionLayoutDebug.DrawOutlines`.

- [ ] **Step 1: Add a failing test for the fallback envelope data**

```csharp
[Fact]
public void ReferenceOutlineRetainsTheLargestTextOffset()
{
    var sizing = new TextOutlineSizing(Width: 10, Height: 4, Clearance: 1.5);

    Assert.Equal(1.5, sizing.Clearance);
}
```

- [ ] **Step 2: Run the focused test to verify it fails**

Run: `dotnet test ../AutoDimensionModule.Tests --filter "FullyQualifiedName~DimensionTextOutlineTests.ReferenceOutline"`

Expected: FAIL because `TextOutlineSizing` has no `Clearance` member.

- [ ] **Step 3: Preserve the reference offset and correct the debug outline**

```csharp
internal readonly record struct TextOutlineSizing(double Width, double Height, double Clearance = 0);
```

```csharp
var outline = new TextOutlineSizing(maxWidth, maxHeight, maxClearance);
```

Pass `view.Scale` to `DimensionTextLayoutSession`. In `RefreshPlacedOutlines`, use these helpers before adding to `PlacedOutlines`:

```csharp
private TextOutline ConfirmedOutline(Dimension dimension, XYZ dragPoint, TextOutline planned)
{
    TopologyPoint normal = CurveNormal(dimension.Curve, dragPoint, planned);
    double textHeight = dimension.DimensionType.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() * viewScale
        ?? sizing.Height - (sizing.Clearance * 2);
    double textOffset = dimension.DimensionType.get_Parameter(BuiltInParameter.TEXT_DIST_TO_LINE)?.AsDouble() * viewScale
        ?? sizing.Clearance;
    return planned.WithGlyphCenter(
        TopologyXyz.ToTopologyPoint(dragPoint),
        normal,
        (textHeight / 2) + textOffset);
}

private static TopologyPoint CurveNormal(Curve curve, XYZ dragPoint, TextOutline planned)
{
    IntersectionResult? result = curve.Project(dragPoint);
    if (result is null)
    {
        return planned.Perpendicular;
    }

    TopologyPoint normal = TopologyXyz.ToTopologyPoint(dragPoint - result.XYZPoint);
    return normal.IsZeroLength() ? planned.Perpendicular : normal.Normalize();
}
```

Replace the direct `WithCenter(TextPosition)` call with `ConfirmedOutline(...)`. Keep the existing `textBoxes.Add(decision.Outline.ToWorldBox())`, so collisions retain the conservative planned envelope. Update the one-line `AGENTS.md` layout-session description to state that green contours use the confirmed drag point plus `TEXT_SIZE` and `TEXT_DIST_TO_LINE`.

- [ ] **Step 4: Run the focused and full test suites**

Run: `dotnet test ../AutoDimensionModule.Tests --filter "FullyQualifiedName~DimensionTextOutlineTests"`

Expected: PASS.

Run: `dotnet test ../AutoDimensionModule.Tests`

Expected: PASS with no failed tests.

- [ ] **Step 5: Build the working Revit target**

Run: `dotnet build -c "Debug.R23"`

Expected: build succeeds with zero errors.

- [ ] **Step 6: Commit the Revit integration and documentation**

```bash
git add AutoDimensionModule/Services/DimensionTextOutline.cs AutoDimensionModule/Services/DimensionTextWidthMeasurer.cs AutoDimensionModule/Services/DimensionTextLayoutSession.cs AutoDimensionModule/Core/PlanDimensionCoordinator.cs AutoDimensionModule/AGENTS.md AutoDimensionModule.Tests/DimensionTextOutlineTests.cs
git commit -m "Draw debug outline at dimension glyph"
```

### Task 3: Verify the graph impact and manual Revit output

**Files:**
- Inspect: `Services/DimensionTextLayoutSession.cs`
- Inspect: `Core/PlanDimensionCoordinator.cs`

**Interfaces:**
- Consumes: the committed corrected debug outline.
- Produces: evidence that only the text-layout debug path changed.

- [ ] **Step 1: Run GitNexus change detection**

Run: `detect_changes({ scope: "all", repo: "RevitBIMFusion" })`

Expected: changed symbols are limited to text-outline/debug-layout flow; no perimeter or room-boundary process is affected.

- [ ] **Step 2: Manually verify in Revit 2023**

1. Build the host project: `dotnet build ../RevitBIMFusion/RevitBIMFusion.csproj -c "Debug.R23"`.
2. Restart Revit 2023 if it was open during deployment.
3. Run Auto Dimension on the supplied Floor Plan.
4. Confirm the green `11 DIM Place` rectangle encloses `100` and is offset from the blue drag point by the displayed type's Text Size and Text Offset.
5. Confirm dimensions, leaders, and red/blue short/long debug lines are unchanged.

- [ ] **Step 3: Record final verification**

State the test and build results, then ask the user to perform the manual Revit check because the desktop Revit session is not controlled by this task.

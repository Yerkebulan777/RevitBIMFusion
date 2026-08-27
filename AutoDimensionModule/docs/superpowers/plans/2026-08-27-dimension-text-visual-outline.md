# Dimension Text Visual Outline Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Draw `11 DIM Place` at the exact Revit-measured size and position of each displayed dimension text.

**Architecture:** Preserve the shared `000` envelope exclusively for placement and collisions. Measure each displayed text through a temporary `TextNote`, combine its measured dimensions with the confirmed Revit drag point and `TEXT_DIST_TO_LINE`, and add only that visual outline to the debug list.

**Tech Stack:** C#, Autodesk Revit API 2019–2026, xUnit, .NET 8 tests.

## Global Constraints

- Support `net47`, `net48`, and `net8.0-windows`; tests remain `net8.0`.
- Use `BuiltInParameter`, never a localized parameter name.
- Do not change placement candidates, collision reservations, leaders, or the created dimensions.
- A failed visual measurement skips the green debug outline; it never falls back to the collision envelope.
- Run GitNexus upstream impact before code edits and `detect-changes` before each commit.

---

### Task 1: Express exact visual-outline geometry without Revit API

**Files:**
- Modify: `Services/DimensionTextOutline.cs`
- Test: `../AutoDimensionModule.Tests/DimensionTextOutlineTests.cs`

**Interfaces:**
- Produces: `DimensionTextGlyphMetrics.CreateOutline(TextOutline planned, TopologyPoint dragPoint, TopologyPoint normal)`.
- Consumes: the existing `TextOutline.WithGlyphCenter` fallback behaviour.

- [ ] **Step 1: Write the failing unit test**

```csharp
[Fact]
public void ExactGlyphOutlineUsesMeasuredSizeAndTextOffset()
{
    var planned = new TextOutline(new TopologyPoint(0, 0), new TopologyPoint(1, 0), 12, 8);
    var metrics = new DimensionTextGlyphMetrics(Width: 7, Height: 4, TextOffset: 2);

    TextOutline actual = metrics.CreateOutline(
        planned, new TopologyPoint(10, 20), new TopologyPoint(0, -1));

    Assert.Equal(new TopologyPoint(10, 16), actual.Center);
    Assert.Equal(7, actual.Width);
    Assert.Equal(4, actual.Height);
}
```

- [ ] **Step 2: Run the focused test and observe RED**

Run: `dotnet test ..\AutoDimensionModule.Tests --filter "FullyQualifiedName~DimensionTextOutlineTests.ExactGlyphOutline"`

Expected: fail because `DimensionTextGlyphMetrics` does not yet exist.

- [ ] **Step 3: Implement the minimal pure record**

```csharp
internal readonly record struct DimensionTextGlyphMetrics(double Width, double Height, double TextOffset)
{
    internal TextOutline CreateOutline(TextOutline planned, TopologyPoint dragPoint, TopologyPoint normal) =>
        new TextOutline(dragPoint, planned.Along, Width, Height)
            .WithGlyphCenter(dragPoint, normal, (Height / 2) + TextOffset);
}
```

- [ ] **Step 4: Run the focused test and observe GREEN**

Run: `dotnet test ..\AutoDimensionModule.Tests --filter "FullyQualifiedName~DimensionTextOutlineTests.ExactGlyphOutline"`

Expected: one passing test.

### Task 2: Measure concrete Revit text and draw only its visual outline

**Files:**
- Modify: `Services/DimensionTextWidthMeasurer.cs`
- Modify: `Services/DimensionTextLayoutSession.cs`
- Modify: `Core/PlanDimensionCoordinator.cs`
- Modify: `AGENTS.md`

**Interfaces:**
- Consumes: `DimensionTextGlyphMetrics`, `Dimension.TextPosition`, `DimensionSegment.ValueString`, and the current `DimensionType`.
- Produces: `DimensionTextLayoutSession.PlacedOutlines` containing only accurate visual glyph outlines.

- [ ] **Step 1: Add visual-metric measurement to `DimensionTextWidthMeasurer`**

Add this method and the private `TextNoteSize` record. Reuse its `TryMeasureTextNote` call from `MeasureReferenceOutline`; retain the current `TextHeightFt` path for collision height.

```csharp
internal bool TryMeasureGlyphMetrics(Dimension dimension, DimensionSegment? segment, out DimensionTextGlyphMetrics metrics)
{
    if (!TryFormatDisplayedText(dimension, segment, out string text)
        || !TryMeasureTextNote(dimension.DimensionType, text, out TextNoteSize size))
    {
        metrics = default;
        return false;
    }

    Parameter? offset = dimension.DimensionType.get_Parameter(BuiltInParameter.TEXT_DIST_TO_LINE);
    if (offset is null)
    {
        metrics = default;
        return false;
    }

    metrics = new DimensionTextGlyphMetrics(size.Width, size.Height, offset.AsDouble() * view.Scale);
    return true;
}

private bool TryMeasureTextNote(DimensionType dimensionType, string text, out TextNoteSize size)
{
    size = default;
    using var transaction = new SubTransaction(doc);
    if (transaction.Start() != TransactionStatus.Started)
    {
        return false;
    }

    try
    {
        TextNoteType? baseType = new FilteredElementCollector(doc)
            .OfClass(typeof(TextNoteType))
            .WhereElementIsElementType()
            .Cast<TextNoteType>()
            .FirstOrDefault();
        if (baseType is null)
        {
            return false;
        }

        var textType = (TextNoteType)baseType.Duplicate($"RevitBIMFusion DIM measure {Guid.NewGuid():N}");
        CopyTextAppearance(textType, dimensionType);
        TextNote note = TextNote.Create(doc, view.Id, XYZ.Zero, text, textType.Id);
        doc.Regenerate();
        BoundingBoxXYZ? box = note.get_BoundingBox(view);
        if (box is null)
        {
            return false;
        }

        double width = note.Width * view.Scale;
        double height = box.Max.Y - box.Min.Y;
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        size = new TextNoteSize(width, height);
        return true;
    }
    catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
    {
        return false;
    }
    finally
    {
        if (transaction.GetStatus() == TransactionStatus.Started)
        {
            _ = transaction.RollBack();
        }
    }
}
```

Implement `TryFormatDisplayedText` with three lines (`Above`, `Prefix + ValueString + Suffix`, `Below`), skipping empty lines. It uses the segment properties when a segment exists and the dimension properties otherwise. No output or fallback outline is produced when every line is empty.

- [ ] **Step 2: Keep collision sizing separate from visual metrics**

Retain `MeasureReferenceOutline()` and all existing `TextOutlineSizing` callers. Replace the layout-session constructor with the following four-argument signature, then retrieve the cached reference size at the beginning of `Place` for collision work only:

```csharp
internal sealed class DimensionTextLayoutSession(DimensionTextWidthMeasurer textWidthMeasurer, PlanHostSnapshot hosts, List<TextOutline> _placedTextOutlines, ILogger? logger)
```

```csharp
TextOutlineSizing sizing = textWidthMeasurer.MeasureReferenceOutline();
```

Update `PlanDimensionCoordinator` to pass `textWidthMeasurer` as the first argument and remove `view.Scale` from this constructor call. The `outlineSizing` local remains unchanged for locked outlines and `DimensionCreator`.

- [ ] **Step 3: Replace the green-outline conversion**

In `RefreshPlacedOutlines`, read the confirmed drag point and request visual metrics for the matching segment. Build the debug outline by calling `DimensionTextGlyphMetrics.CreateOutline` with the existing curve normal. If metrics cannot be obtained, log one warning and omit the green outline. Do not change `textBoxes.Add(decision.Outline.ToWorldBox())`.

```csharp
if (!textWidthMeasurer.TryMeasureGlyphMetrics(dimension, outline.Segment, out DimensionTextGlyphMetrics metrics))
{
    logger?.LogWarning(
        "dimensions text outline skip: dimension {DimensionId}, segment {SegmentIndex}, glyph metrics unavailable",
        dimension.Id,
        outline.SegmentIndex);
    continue;
}

TopologyPoint normal = CurveNormal(dimension.Curve, position, outline.Outline);
PlacedOutlines.Add(metrics.CreateOutline(
    outline.Outline,
    TopologyXyz.ToTopologyPoint(position),
    normal));
```

- [ ] **Step 4: Update the project guide**

Update the `DimensionTextLayoutSession` description in `AGENTS.md`: `11 DIM Place` is a per-segment `TextNote`-measured visual outline; the shared `000` contour continues to be the collision envelope.

### Task 3: Verify and commit

**Files:**
- Test: `../AutoDimensionModule.Tests/DimensionTextOutlineTests.cs`

- [ ] **Step 1: Run the focused and full test suites**

Run: `dotnet test ..\AutoDimensionModule.Tests --filter "FullyQualifiedName~DimensionTextOutlineTests"`

Expected: all `DimensionTextOutlineTests` pass.

Run: `dotnet test ..\AutoDimensionModule.Tests`

Expected: zero failed tests.

- [ ] **Step 2: Build the Revit 2023 module target**

Run: `dotnet build -c Debug.R23`

Expected: zero build errors.

- [ ] **Step 3: Check graph scope before commit**

Run: `node ..\.gitnexus\run.cjs detect-changes -r RevitBIMFusion --scope compare --base-ref 0f1965a1`

Expected: only text measurement, text-layout debug, coordinator construction, tests, and guide documentation are affected.

- [ ] **Step 4: Commit only task files**

```powershell
git add Services/DimensionTextOutline.cs Services/DimensionTextWidthMeasurer.cs Services/DimensionTextLayoutSession.cs Core/PlanDimensionCoordinator.cs AGENTS.md ../AutoDimensionModule.Tests/DimensionTextOutlineTests.cs docs/superpowers/specs/2026-08-27-dimension-text-visual-outline-design.md docs/superpowers/plans/2026-08-27-dimension-text-visual-outline.md
git commit -m "Draw exact dimension text debug outline"
```

- [ ] **Step 5: Manually verify in Revit**

Run Auto Dimension in a Floor Plan containing values such as `325`. The green `11 DIM Place` rectangle must hug the visible text, while the actual placement, leaders, and red/blue debug lines remain unchanged.

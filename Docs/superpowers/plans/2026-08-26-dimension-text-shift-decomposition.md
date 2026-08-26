# Dimension Text Shift Decomposition Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Разделить планирование и применение сдвига текста размера, сохранив текущее поведение и публичный API.

**Architecture:** `DimensionTextShiftHelper` остаётся единственной публичной точкой входа. Внутри него подготовка кандидата, расчёт целевой позиции и запись в Revit станут отдельными методами; расчёт вернёт неизменяемый результат до формирования записи, чтобы позже в него можно было добавить геометрию коллизий.

**Tech Stack:** C#, Revit API 2019–2026, xUnit, .NET SDK.

## Global Constraints

- Сигнатура `DimensionTextShiftHelper.ShiftOverflowingEndTexts` не меняется.
- Поведение переполнения, направления, логи и порядок `DIM_LEADER`/`HasLeader` до `TextPosition` сохраняются.
- Поддерживаются `net47`, `net48` и `net8.0-windows`; `HasLeader` остаётся исключён из Revit 2019.
- Коллизии не реализуются в этой задаче.

---

### Task 1: Разделить подготовку, вычисление и применение позиции

**Files:**
- Modify: `RevitUtils/Helpers/DimensionTextShiftHelper.cs:12-215`
- Test: `AutoDimensionModule.Tests/DimensionTextShiftDeltaTests.cs`

**Interfaces:**
- Consumes: `ShiftCandidate`, `WidthRule`, `DimensionTextShiftDelta`, `DimensionTextShiftSideResolver`.
- Produces: private `ShiftPlacement` containing `ShiftCandidate`, `TextWidth`, `Shift` and `Position`; `TryCalculatePlacement(ShiftCandidate candidate, WidthRule rule, string targetDescription)` returning nullable `ShiftPlacement`; `EnqueuePlacement(Dimension dimension, ShiftPlacement placement, WidthRule rule, List<Action> writes, string targetDescription)`; `ApplyPlacement(Dimension dimension, ShiftPlacement placement, ILogger? logger)`.

- [ ] **Step 1: Run the existing direction-policy tests as the refactoring baseline**

Run: `dotnet test AutoDimensionModule.Tests --filter FullyQualifiedName~DimensionTextShift`

Expected: PASS for `DimensionTextShiftDeltaTests`, `DimensionTextShiftSideTests`, and `DimensionTextShiftSizingTests`.

- [ ] **Step 2: Introduce the immutable calculated-placement result**

In `DimensionTextShiftHelper`, place this private record next to `ShiftCandidate`:

```csharp
private readonly record struct ShiftPlacement(
    ShiftCandidate Candidate,
    double TextWidth,
    double Shift,
    XYZ Position);
```

This result is the boundary between geometry calculation and Revit mutation; it must not assign `TextPosition` or modify `Dimension`.

- [ ] **Step 3: Extract the current overflow calculation into `TryCalculatePlacement`**

Move the width validation, overflow check, shift-distance calculation and position calculation out of `TryEnqueue`. Preserve the current expression exactly:

```csharp
double shift = (candidate.Length / 2) + (textWidth / 2) + rule.ExtraGap;
XYZ position = candidate.TextPosition + (candidate.AwayFromReferences * shift);
if (candidate.IncludeAlong)
{
    position += candidate.AlongOutward * shift;
}
```

Return `null` for non-positive width and non-overflowing text after writing the existing diagnostic message; otherwise return `new ShiftPlacement(candidate, textWidth, shift, position)`.

- [ ] **Step 4: Separate queueing from the Revit write**

Replace the write closure inside `TryEnqueue` with two methods. `EnqueuePlacement` writes the existing overflow diagnostic and adds a closure; `ApplyPlacement` preserves the mandatory leader ordering:

```csharp
private static void ApplyPlacement(Dimension dimension, ShiftPlacement placement, ILogger? logger)
{
    if (!placement.Candidate.AwayFromReferences.IsZeroLength())
    {
        EnableOffLineText(dimension, logger);
    }

    placement.Candidate.Assign(placement.Position);
}
```

`TryPlanWhole` and `TryPlanSegment` keep their current candidate construction and call the renamed planning method. No caller outside the class changes.

- [ ] **Step 5: Verify the direction-policy regression suite**

Run: `dotnet test AutoDimensionModule.Tests --filter FullyQualifiedName~DimensionTextShift`

Expected: PASS with the same tests as Step 1.

- [ ] **Step 6: Build the supported working Revit target**

Run: `dotnet build -c "Debug.R23"`

Expected: `Build succeeded` with no new warnings or errors from `RevitUtils` or `AutoDimensionModule`.

- [ ] **Step 7: Review the changed execution scope and commit**

Run: GitNexus `detect_changes({ scope: "all", base_ref: "master" })`, then inspect `git diff --check`.

Expected: only `RevitUtils/Helpers/DimensionTextShiftHelper.cs` is a production-code change; execution flow remains AutoDimension text shifting.

```powershell
git add RevitUtils/Helpers/DimensionTextShiftHelper.cs
git commit -m "Refactor dimension text shift planning"
```


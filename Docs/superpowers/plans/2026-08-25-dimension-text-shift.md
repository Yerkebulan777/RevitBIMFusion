# Сдвиг текста размерной цепочки Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Сдвигать каждый переполненный сегмент, направляя крайние сегменты наружу, и один раз измерять ширину трёхзначного текста на запуск.

**Architecture:** Чистая политика выбирает сторону каждого сегмента и остаётся независимой от Revit API. Общий Revit-хелпер применяет эту политику, а AutoDimension лениво создаёт временные `TextNote` для двух выбранных типов, усредняет их ширину и кэширует результат.

**Tech Stack:** C#, Revit API 2019–2026, xUnit/net8.0.

**Spec:** `docs/superpowers/specs/2026-08-25-dimension-text-shift-design.md`

## Global Constraints

- Поддерживать `net47`, `net48` и `net8.0-windows`.
- Не добавлять зависимостей и не изменять публичные API.
- Временные объекты Revit создавать только внутри `SubTransaction` и откатывать.

---

### Task 1: Политика направления и выбор ширины

**Files:**
- Create: `RevitUtils/Helpers/DimensionTextShiftSide.cs`
- Create: `AutoDimensionModule/Services/DimensionTextWidthPolicy.cs`
- Modify: `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`
- Create: `AutoDimensionModule.Tests/DimensionTextShiftSideTests.cs`
- Create: `AutoDimensionModule.Tests/DimensionTextWidthPolicyTests.cs`

**Interfaces:**
- Produces: `DimensionTextShiftSide.Resolve(int segmentIndex, int segmentCount, int precedingShiftCount)`.
- Produces: `DimensionTextWidthPolicy.Resolve(string? valueString, double estimatedWidth, double measuredThreeDigitWidth)`.

- [ ] **Step 1: Write failing tests**

```csharp
Assert.Equal(DimensionTextShiftSide.Start, DimensionTextShiftSide.Resolve(0, 4, 0));
Assert.Equal(DimensionTextShiftSide.End, DimensionTextShiftSide.Resolve(3, 4, 2));
Assert.Equal(DimensionTextShiftSide.End, DimensionTextShiftSide.Resolve(1, 4, 1));
Assert.Equal(1.2, DimensionTextWidthPolicy.Resolve("150", 0.8, 1.2));
```

- [ ] **Step 2: Run the focused tests and verify they fail**

Run: `dotnet test ../AutoDimensionModule.Tests --filter "FullyQualifiedName~DimensionTextShiftSideTests|FullyQualifiedName~DimensionTextWidthPolicyTests"`

Expected: compilation failure because the policy types do not yet exist.

- [ ] **Step 3: Implement the minimum pure policy**

```csharp
if (segmentIndex == 0) return Start;
if (segmentIndex == segmentCount - 1) return End;
return precedingShiftCount % 2 == 0 ? Start : End;
```

- [ ] **Step 4: Run the focused tests and verify they pass**

Run: `dotnet test ../AutoDimensionModule.Tests --filter "FullyQualifiedName~DimensionTextShiftSideTests|FullyQualifiedName~DimensionTextWidthPolicyTests"`

Expected: PASS.

### Task 2: Применение политики и реальный замер

**Files:**
- Modify: `RevitUtils/Helpers/DimensionTextShiftHelper.cs:58-90`
- Create: `AutoDimensionModule/Services/DimensionTextWidthMeasurer.cs`
- Modify: `AutoDimensionModule/Core/PlanDimensionCoordinator.cs:38-120`

**Interfaces:**
- Consumes: `DimensionTextShiftSide.Resolve` и `DimensionTextWidthPolicy.Resolve`.
- Produces: `DimensionTextWidthMeasurer.MeasureWidth(string? valueString, DimensionTextShiftSizing sizing)`.

- [ ] **Step 1: Apply the shift-side policy**

Replace the two endpoint-only calls in `PlanWrites` with an ordered loop. Count only newly queued writes. Use `Start` for the first segment, `End` for the last, and the alternating policy for inner segments.

- [ ] **Step 2: Add a lazy TextNote measurer**

On the first all-digit three-character label, create one temporary note per distinct selected `DimensionType`, copy font, size, style, underline, and width scale into a duplicated `TextNoteType`, regenerate, read `Width * view.Scale`, and roll back the `SubTransaction`. Average two different selected types; reuse the one value when the type IDs match. Fall back to the existing sizing calculation if measurement cannot be read.

- [ ] **Step 3: Wire the measurer into `PlanDimensionCoordinator`**

Construct one measurer for the command. For every created dimension, pass a delegate that selects the cached measured width only for a three-digit value; retain the selected type's existing calculated width for all other labels.

### Task 3: Verify integration

**Files:**
- Modify: `AutoDimensionModule/AGENTS.md`

- [ ] **Step 1: Update the module guide**

Document that all overflowing chain segments shift, with ends outward, and three-digit text uses the lazily cached averaged `TextNote` width.

- [ ] **Step 2: Run focused and complete tests**

Run: `dotnet test ../AutoDimensionModule.Tests`

Expected: PASS with no failed tests.

- [ ] **Step 3: Run the Revit 2023 build**

Run: `dotnet build ../RevitBIMFusion/RevitBIMFusion.csproj -c "Debug.R23"`

Expected: exit code 0.

- [ ] **Step 4: Inspect changed execution flow**

Run GitNexus `detect_changes()` and confirm only the Auto Dimension execution path is affected.

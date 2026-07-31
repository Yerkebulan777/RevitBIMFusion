# Perimeter Probe Clearance Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Вывести пробные ячейки наружной стороны за собственный растровый штамп стены и устранить погрешность числа продольных проб.

**Architecture:** Изменение локализовано в `GridFloodFill`: поперечное смещение учитывает половину содержащей ячейки, а вычисление числа проб компенсирует двоичную погрешность математически целого отношения. Публичный алгоритм отбора и пороги не меняются.

**Tech Stack:** C#; Autodesk Revit API `XYZ`; net48 / `Debug.R23`.

## Global Constraints

- `PerimeterGridCellMm = 300`.
- `PerimeterMinFacadeLengthMm = 500`.
- `PerimeterFacadeRatio = 0.5`.
- Торцевой отступ `min(CellSize, Length / 4)` сохраняется.
- 4-связный flood-fill и растеризация штампов не меняются.
- Диагностический evidence-лог сохраняется.
- Минимальное число продольных проб равно 10; расчётные значения выше 10 сохраняются.
- Собирать для проверки только `Debug.R23`.

---

### Task 1: Raster-aware смещение и точное число проб

**Files:**
- Modify: `RevitUtils/Helpers/GridFloodFill.cs`
- Modify: `Docs/AutoDimension.md`

**Interfaces:**
- Consumes: `StampHalfWidth(double)`, `CellSize`, `samplingLength`.
- Produces: неизменённые публичные методы `ProbeOffset`, `MeasureOutsideLength`, `VoteOutsideSide`.

- [ ] **Step 1: Исправить поперечное смещение**

Добавить константу:

```csharp
private const double ProbeCellClearanceFactor = 0.51;
```

Изменить формулу:

```csharp
public double ProbeOffset(double halfWidthFt) =>
    StampHalfWidth(halfWidthFt) + (CellSize * ProbeCellClearanceFactor);
```

- [ ] **Step 2: Компенсировать floating-point truncation**

Добавить константу:

```csharp
private const double SampleCountEpsilon = 1e-9;
```

Число проб вычислять так:

```csharp
int samples = Math.Max(1, (int)Math.Floor((usableLength / CellSize) + SampleCountEpsilon));
```

Обернуть расчёт минимумом:

```csharp
int samples = Math.Max(10, (int)Math.Floor((usableLength / CellSize) + SampleCountEpsilon));
```

- [ ] **Step 3: Синхронизировать документацию**

В `Docs/AutoDimension.md` заменить описание `ProbeOffset` на `StampHalfWidth + 0.51 × PerimeterGridCellMm` и пояснить компенсацию центра ячейки.

### Task 2: Проверка R23

**Files:**
- Verify: `RevitUtils/Helpers/GridFloodFill.cs`
- Verify: `AutoDimensionModule/Services/PerimeterElementFinder.cs`

**Interfaces:**
- Consumes: изменённый `ProbeOffset` и существующий evidence-лог.
- Produces: развёрнутую сборку `Debug.R23` для проверки в Revit.

- [ ] **Step 1: Проверить численные инварианты**

Для `CellSize=300` убедиться, что минимальное расстояние центра пробной ячейки от оси больше `StampHalfWidth`, а стена 2400 мм получает 10 проб.

- [ ] **Step 2: Собрать R23**

```powershell
dotnet restore RevitBIMFusion.sln --property:Configuration=Debug.R23
dotnet build RevitBIMFusion.sln --configuration Debug.R23 --no-restore --verbosity minimal
```

Expected: exit code 0, 0 errors.

- [ ] **Step 3: Проверить diff**

```powershell
git diff --check
```

Expected: нет whitespace errors. Коммит реализации не выполнять из-за существующих пользовательских изменений в тех же файлах.

# Concave Perimeter Grid Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Сохранить grid 300 мм и правило отбора 500 мм / 0.5, зафиксировав диагностику пропусков наружных стен.

**Architecture:** Размер ячейки становится централизованным порогом `PlanDimensionThresholds.PerimeterGridCellMm`. Существующие `GridFloodFill`, 4-связная заливка и минимальная полу-толщина штампа в одну ячейку не меняются; `PerimeterElementFinder` получает только новые значения и агрегированный диагностический итог.

**Tech Stack:** C#; Autodesk Revit API; Microsoft.Extensions.Logging; net47, net48, net8.0-windows.

## Global Constraints

- Grid поиска периметра: 300 мм.
- Абсолютный порог наружной длины: 500 мм.
- Долевой порог наружной длины: 0.5.
- Не изменять 4-связный flood-fill и `GridFloodFill.StampHalfWidth`.
- Сохранить незакоммиченные пользовательские изменения поиска колонн.

---

### Task 1: Пороги и классификация периметра

**Files:**
- Modify: `AutoDimensionModule/Core/PlanDimensionThresholds.cs`
- Modify: `AutoDimensionModule/Services/PerimeterElementFinder.cs`

**Interfaces:**
- Consumes: `UnitManager.MmToFoot(double)`, `GridFloodFill.MeasureOutsideLength(XYZ, XYZ, double)`.
- Produces: `PlanDimensionThresholds.PerimeterGridCellMm`, прежний контракт `FindPerimeterElements(IList<Element>, bool, ILogger?)`.

- [ ] **Step 1: Централизовать значения порогов**

Добавить в `PlanDimensionThresholds`:

```csharp
/// <summary>Размер ячейки flood-fill для поиска наружного периметра.</summary>
public const double PerimeterGridCellMm = 300.0;
```

Установить:

```csharp
public const double PerimeterMinFacadeLengthMm = 500.0;
public const double PerimeterFacadeRatio = 0.5;
```

- [ ] **Step 2: Использовать централизованный grid и обновить пояснение правила**

В `PerimeterElementFinder` заменить поле на:

```csharp
private static readonly double _gridCellSize = UnitManager.MmToFoot(PlanDimensionThresholds.PerimeterGridCellMm);
```

В пояснении `IsExposedEnough` заменить 600 мм на 500 мм без изменения тела метода.

- [ ] **Step 3: Добавить один диагностический итог после классификации**

До цикла по `evidence` завести счётчики принятых кривых и отказов по абсолютному и долевому правилам. В цикле классифицировать отказ теми же выражениями, что использует `IsExposedEnough`, а после цикла выполнить один вызов:

```csharp
logger?.LogDebug(
    "Perimeter classification: curveAccepted={CurveAccepted}, absoluteRejected={AbsoluteRejected}, ratioRejected={RatioRejected}, candidates={Candidates}",
    curveAccepted,
    absoluteRejected,
    ratioRejected,
    candidates.Count);
```

- [ ] **Step 4: Проверить форматирование изменённых файлов**

Run:

```powershell
dotnet format --include AutoDimensionModule/Core/PlanDimensionThresholds.cs AutoDimensionModule/Services/PerimeterElementFinder.cs --no-restore
```

Expected: команда завершается с кодом 0 и не меняет посторонние файлы.

### Task 2: Документация и сборка

**Files:**
- Modify: `AutoDimensionModule/AGENTS.md`
- Modify: `Docs/AutoDimension.md`

**Interfaces:**
- Consumes: значения `PerimeterGridCellMm`, `PerimeterMinFacadeLengthMm`, `PerimeterFacadeRatio`.
- Produces: актуальное описание алгоритма и таблица порогов.

- [ ] **Step 1: Синхронизировать документацию**

Зафиксировать grid 300 мм и заменить порог 600 мм на 500 мм. Сохранить формулировку логического правила: абсолютный и долевой пороги применяются одновременно к длинным осям.

- [ ] **Step 2: Проверить отсутствие устаревших значений в активной документации**

Run:

```powershell
rg -n "PerimeterMinFacadeLengthMm|PerimeterGridCellMm|ось <600|≥600|grid.*150" AutoDimensionModule/AGENTS.md AutoDimensionModule/Core/PlanDimensionThresholds.cs AutoDimensionModule/Services/PerimeterElementFinder.cs Docs/AutoDimension.md
```

Expected: активное описание содержит grid 300 мм, абсолютный порог 500 мм и долю 0.5; 600 мм остаётся только в нерелевантных примерах геометрии, если такие есть.

- [ ] **Step 3: Собрать поддерживаемые конфигурации**

Run последовательно:

```powershell
dotnet build -c "Debug.R19"
dotnet build -c "Debug.R23"
dotnet build -c "Debug.R26"
```

Expected: каждая команда завершается с `Build succeeded`, без новых ошибок.

- [ ] **Step 4: Проверить область изменений**

Run `detect_changes({scope: "all"})` и `git diff --check`. Expected: затронут только поток отбора периметра DIM и связанная документация; пользовательские изменения колонн сохранены.

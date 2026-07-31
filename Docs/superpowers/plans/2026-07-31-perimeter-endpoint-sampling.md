# Perimeter Endpoint Sampling Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Исключить влияние штампов примыкающих стен на пробы наружной стороны у торцов Г-образного фасада.

**Architecture:** Единая раскладка проб остаётся внутри `GridFloodFill.CountOutsideSamples`. Метод возвращает также фактическое число проб, чтобы `MeasureOutsideLength` нормировал результат на полную длину исходной оси; `VoteOutsideSide` использует те же точки без отдельной логики.

**Tech Stack:** C#; Autodesk Revit API `XYZ`; net47, net48, net8.0-windows.

## Global Constraints

- `PerimeterGridCellMm = 300`.
- `PerimeterMinFacadeLengthMm = 500`.
- `PerimeterFacadeRatio = 0.5`.
- Не изменять 4-связный flood-fill и толщину штампа.
- Сохранить незакоммиченные пользовательские изменения колонн.

---

### Task 1: Торцевой отступ раскладки проб

**Files:**
- Modify: `RevitUtils/Helpers/GridFloodFill.cs`
- Modify: `Docs/AutoDimension.md`

**Interfaces:**
- Consumes: `CellSize`, `XYZ start`, `XYZ end`, `double samplingLength`.
- Produces: private `(int Plus, int Minus, int Samples) CountOutsideSamples(...)`; публичные контракты `MeasureOutsideLength` и `VoteOutsideSide` не меняются.

- [ ] **Step 1: Вернуть число проб из `CountOutsideSamples`**

Изменить возвращаемый tuple и оба вызывающих места:

```csharp
(int plus, int minus, int samples) = CountOutsideSamples(start, end, halfWidthFt, side, length);
double perSample = length / samples;
```

```csharp
(int plus, int minus, int _) = CountOutsideSamples(
    axis.GetEndPoint(0),
    axis.GetEndPoint(1),
    halfWidthFt,
    side,
    axis.Length);
```

- [ ] **Step 2: Усечь зону проб у торцов**

В начале `CountOutsideSamples` вычислить:

```csharp
XYZ segment = end - start;
double endInset = Math.Min(CellSize, samplingLength * 0.25);
double usableLength = samplingLength - (2 * endInset);
int samples = Math.Max(1, (int)(usableLength / CellSize));
double startFraction = endInset / samplingLength;
double usableFraction = usableLength / samplingLength;
```

Точку каждой пробы размещать в центральной части оси:

```csharp
double sampleFraction = startFraction + (usableFraction * ((index + 0.5) / samples));
XYZ point = start + (segment * sampleFraction);
```

Возвращать фактическое число проб:

```csharp
return (plus, minus, samples);
```

- [ ] **Step 3: Синхронизировать документацию**

В `Docs/AutoDimension.md` указать, что пробы берутся по центральной части оси с торцевым отступом `min(PerimeterGridCellMm, Length / 4)`, а их результат нормируется на полную длину.

- [ ] **Step 4: Отформатировать изменённый код**

Run:

```powershell
dotnet format --include RevitUtils/Helpers/GridFloodFill.cs --no-restore
```

Expected: exit code 0; посторонние файлы не изменены.

### Task 2: Проверка совместимости и контрольный запуск

**Files:**
- Verify: `RevitUtils/Helpers/GridFloodFill.cs`
- Verify: `AutoDimensionModule/Services/PerimeterElementFinder.cs`

**Interfaces:**
- Consumes: неизменённые публичные методы `MeasureOutsideLength` и `VoteOutsideSide`.
- Produces: сборки для Revit 2019, 2023 и 2026.

- [ ] **Step 1: Собрать поддерживаемые конфигурации**

Run:

```powershell
dotnet build -c "Debug.R19"
dotnet build -c "Debug.R23"
dotnet build -c "Debug.R26"
```

Expected: три `Build succeeded`, 0 errors.

- [ ] **Step 2: Проверить diff**

Run `git diff --check` и `detect_changes({scope: "all"})`.

Expected: изменение ограничено раскладкой проб, диагностикой периметра и синхронизированной документацией. Если GitNexus недоступен, зафиксировать ошибку инструмента и проверить прямые ссылки через `rg`.

- [ ] **Step 3: Проверить исходный симптом в Revit**

После перезапуска Revit выполнить DIM на `TEST_AR1_M3`.

Expected: ElementId `4882573` находится в `selected`, отсутствует в `absolute`; список внутренних кандидатов не растёт массово относительно контрольных 60 элементов.

Коммит реализации не выполнять: рабочая копия содержит ранее существовавшие пользовательские изменения в тех же файлах.

# Offset Perimeter Debug Contour Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Нарисовать один замкнутый красный контур с наружным отступом 1000 мм и записать ясный лаконичный итог операции.

**Architecture:** Существующий граф наружных подотрезков и направленный обход граней остаются источником топологии. После выбора внешнего цикла фасадные опорные прямые смещаются по наружной нормали на `PerimeterOffsetMm`, соседние смещённые прямые пересекаются, а готовый цикл проверяется до начала отрисовки. Построитель возвращает линии и компактную статистику, чтобы `PerimeterDimensionService` записал одну итоговую строку после отрисовки.

**Tech Stack:** C#, Autodesk Revit API (`Wall`, `Line`, `XYZ`, `View`), `GridFloodFill`, `WallFaceReferenceHelper`, Microsoft.Extensions.Logging.

## Global Constraints

- Наружный отступ равен `PlanDimensionThresholds.PerimeterOffsetMm` (1000 мм).
- Создаётся только один замкнутый красный контур.
- Отдельные диагональные соединители и скосы не создаются.
- Частичный контур не рисуется.
- Production-размеры и room-размеры не меняются.
- В штатном случае записывается одна итоговая строка.
- При отказе записывается одно краткое предупреждение с этапом и причиной.
- Поэлементное логирование не используется.

---

### Task 1: Смещение и проверка замкнутого контура

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs`

**Interfaces:**
- Consumes: существующий внешний `ContourCycle`, `PlanDimensionThresholds.PerimeterOffsetMm`, `GridFloodFill`.
- Produces: `PerimeterContourBuilder.BuildResult` с готовыми линиями и счётчиками этапов.

- [ ] **Step 1: Добавить компактный результат построения**

Сделать `PerimeterContourBuilder` и его `Build` внутренними для модуля, удалить XML-doc с внутреннего метода и добавить два вложенных record-типа с конструкторами не длиннее пяти параметров:

```csharp
internal sealed record GraphStats(int CandidateWalls, int ExteriorPieces, int PrunedEdges, int Faces, int ExteriorCycles);

internal sealed record BuildResult(List<Line> Lines, GraphStats Graph, int SelectedSides, double OffsetMm, bool IsClosed);
```

`Build` изменить на:

```csharp
internal static BuildResult Build(IReadOnlyList<Wall> candidateWalls, IReadOnlyList<Wall> allWalls, GridFloodFill outsideGrid, View view, ILogger? logger = null)
```

Для раннего отказа возвращать пустые `Lines`, уже известные счётчики, `SelectedSides = 0` и `IsClosed = false`. Например, при отсутствии стен:

```csharp
return new BuildResult([], new GraphStats(0, 0, 0, 0, 0), 0, offsetMm, false);
```

После поиска циклов использовать фактические значения:

```csharp
var graphStats = new GraphStats(candidateAxes.Count, pieces.Count, prunedEdges, cycleSearch.FaceCount, cycles.Count);
```

- [ ] **Step 2: Смещать фасадные прямые наружу**

В `Build` вычислить отступ один раз:

```csharp
double offsetMm = PlanDimensionThresholds.PerimeterOffsetMm;
double offset = UnitManager.MmToFoot(offsetMm);
```

Передать `offset` в `BuildFacadeContour` и `BuildFacadeSides`. В `BuildFacadeSides` сохранить существующее определение наружной нормали и сместить начало опорной прямой:

```csharp
XYZ outward = cycle.Area > 0 ? left.Negate() : left;
var facadeOrigin = new XYZ(faceCenter.X, faceCenter.Y, view.Origin.Z);
XYZ origin = facadeOrigin + (outward * offset);
sides.Add(new FacadeSide(piece.Wall, origin, direction, oriented.Start.Point, oriented.End.Point));
```

Существующий `TryGetCorner` пересекает уже смещённые опорные прямые. Дополнительные соединительные линии не добавлять.

- [ ] **Step 3: Проверить цикл до отрисовки**

Добавить проверку последовательных концов:

```csharp
private static bool IsClosed(IReadOnlyList<Line> contour, double tolerance)
{
    if (contour.Count < 3)
    {
        return false;
    }

    for (int index = 0; index < contour.Count; index++)
    {
        XYZ end = contour[index].GetEndPoint(1);
        XYZ nextStart = contour[(index + 1) % contour.Count].GetEndPoint(0);

        if (end.DistanceTo(nextStart) > tolerance)
        {
            return false;
        }
    }

    return true;
}
```

Добавить проверку, что середина каждой стороны находится в `Outside`:

```csharp
private static bool IsOutside(IReadOnlyList<Line> contour, GridFloodFill outsideGrid)
{
    foreach (Line line in contour)
    {
        XYZ middle = line.Evaluate(0.5, true);

        if (!outsideGrid.IsOutside(middle.X, middle.Y))
        {
            return false;
        }
    }

    return true;
}
```

Проверить непоследовательные пары сторон на пересечение в XY. Соседние стороны и пара `последняя/первая` пропустить; пересечение остальных пар означает самопересекающийся offset-контур и полный отказ от отрисовки.

Если любая проверка не прошла, записать одно warning:

```csharp
logger?.LogWarning(
    "Контур периметра: отказ на этапе проверки offset-контура, замкнут={Closed}, снаружи={Outside}, самопересечение={SelfIntersection}",
    isClosed,
    isOutside,
    hasSelfIntersection);
```

Вернуть пустые линии, чтобы `DrawDebugLines` не создал частичный контур.

- [ ] **Step 4: Упростить одноразовые вспомогательные типы**

Заменить `CycleSearchResult` именованным tuple:

```csharp
private static (List<ContourCycle> Cycles, int FaceCount) FindCycles(ContourGraph graph, GridFloodFill outsideGrid)
```

Направленный `HalfEdgeKey` и угловой обход граней сохранить: они нужны для узлов с несколькими рёбрами.

---

### Task 2: Одна итоговая строка журнала

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterDimensionService.cs`

**Interfaces:**
- Consumes: `PerimeterContourBuilder.BuildResult`.
- Produces: красные `DetailCurve` и одна итоговая информационная запись.

- [ ] **Step 1: Использовать результат построителя**

Заменить получение списка:

```csharp
PerimeterContourBuilder.BuildResult result =
    PerimeterContourBuilder.Build(candidateWalls, allWalls, outsideGrid, view, logger);
```

Рисовать только `result.Lines`.

- [ ] **Step 2: Записать один лаконичный итог**

После цикла отрисовки записать:

```csharp
logger?.LogInformation(
    "Шаг 1c debug: красный offset-контур — стен={Walls}, частей={Pieces}, тупиков={Pruned}, граней={Faces}, циклов={Cycles}, сторон={Sides}, offset={OffsetMm:F0} мм, замкнут={Closed}, нарисовано={Drawn}/{Total}",
    result.Graph.CandidateWalls,
    result.Graph.ExteriorPieces,
    result.Graph.PrunedEdges,
    result.Graph.Faces,
    result.Graph.ExteriorCycles,
    result.SelectedSides,
    result.OffsetMm,
    result.IsClosed,
    drawn,
    result.Lines.Count);
```

Удалить прежнюю информационную строку из `PerimeterContourBuilder.Build`, чтобы штатный запуск не дублировался. Warning на раннем отказе оставить только в месте отказа.

---

### Task 3: Проверка и развёртывание

**Files:**
- Verify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs`
- Verify: `AutoDimensionModule/Services/PerimeterDimensionService.cs`

**Interfaces:**
- Produces: собранную и развёрнутую DLL Revit 2026.

- [ ] **Step 1: Проверить формат diff**

Run:

```powershell
git diff --check
```

Expected: exit code `0`.

- [ ] **Step 2: Собрать и развернуть Revit 2026**

Run:

```powershell
dotnet build RevitBIMFusion.sln --configuration Debug.R26
```

Expected: `0 Warning(s)`, `0 Error(s)` и строка развёртывания в `%APPDATA%\Autodesk\Revit\Addins\2026`.

- [ ] **Step 3: Сверить DLL**

Run:

```powershell
$local = 'AutoDimensionModule\bin\Debug.R26\net8.0-windows7.0\AutoDimensionModule.dll'
$deployed = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2026\RevitBIMFusion\AutoDimensionModule.dll'
(Get-FileHash $local).Hash -eq (Get-FileHash $deployed).Hash
```

Expected: `True`.

- [ ] **Step 4: Проверить область изменений**

Run:

```text
detect_changes({scope: "unstaged", repo: "RevitBIMFusion"})
```

Expected: изменения ограничены debug-контуром; risk `LOW` или `MEDIUM`.

- [ ] **Step 5: Ручной smoke-test в Revit**

Перезапустить Revit 2026 и запустить AutoDimension в debug-режиме на текущем плане. Проверить:

1. Красные линии образуют один визуально замкнутый контур.
2. Контур находится на 1000 мм снаружи наружных граней.
3. У выступов и отступов нет диагональных скосов.
4. В DIM-логе есть одна строка `Шаг 1c debug: красный offset-контур`.
5. При отказе красные линии не создаются, а warning содержит этап и причину.
6. Узкий отступ, где offset-линии пересекаются сами с собой, не создаёт частичный контур.

# Perimeter Architecture Simplification Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Централизовать наружные grid-пробы, вынести чистую contour-математику из Revit adapter и удалить неактуальный test project.

**Architecture:** `GridFloodFill` становится единственным владельцем точек наружных проб. `AutoDimensionTopology.PlanarContourBuilder` получает support lines и возвращает проверенные углы контура; `PerimeterContourBuilder` только собирает Revit evidence и создаёт Revit `Line`.

**Tech Stack:** C#, Revit API, `net47`, `net48`, `net8.0-windows`, MSBuild.

## Global Constraints

- Production-размеры создаются только для прямолинейных стен.
- Grid evidence и centroid fallback не меняются.
- Topology selection остаётся в `PerimeterElementFinder`.
- `PerimeterFindResult` содержит только `Elements`, `Grid` и `Topology`.
- Числовые пороги и geometry dependencies не меняются.
- `AutoDimensionTopology.Tests` удаляется без замены; тесты не создаются и не запускаются.
- Каждый пакет проходит formatter и сборки R19, R23, R26.

---

### Task 1: Единый sampling наружной области

**Files:**
- Modify: `AutoDimensionModule/Services/GridFloodFill.cs`
- Modify: `AutoDimensionModule/Services/PerimeterElementFinder.cs`

**Interfaces:**
- Produces: `bool GridFloodFill.IsSegmentOutside(XYZ start, XYZ end, double halfWidthFt)`
- Keeps: `int GridFloodFill.VoteOutsideSide(Wall wall, XYZ side)`

- [ ] **Step 1: Выполнить GitNexus impact**

Проверить upstream impact для `GridFloodFill.VoteOutsideSide`,
`PerimeterElementFinder.IsSegmentOutside` и
`PerimeterElementFinder.CollectFloodCandidates`. При HIGH/CRITICAL сообщить blast radius.

- [ ] **Step 2: Добавить единую реализацию проб**

В `GridFloodFill` добавить public guard для точечного footprint и общий private подсчёт:

```csharp
public bool IsSegmentOutside(XYZ start, XYZ end, double halfWidthFt)
{
    XYZ segment = end - start;

    if (segment.GetLength() < 1e-9)
    {
        double offset = ProbeOffset(halfWidthFt);
        return IsOutside(start.X + offset, start.Y)
            || IsOutside(start.X - offset, start.Y)
            || IsOutside(start.X, start.Y + offset)
            || IsOutside(start.X, start.Y - offset);
    }

    XYZ side = XYZ.BasisZ.CrossProduct(segment.Normalize());
    (int plus, int minus) = CountOutsideSamples(start, end, halfWidthFt, side);
    return plus > 0 || minus > 0;
}

private (int Plus, int Minus) CountOutsideSamples(XYZ start, XYZ end, double halfWidthFt, XYZ side)
{
    XYZ segment = end - start;
    int samples = Math.Max(1, (int)(segment.GetLength() / CellSize));
    double offset = ProbeOffset(halfWidthFt);
    int plus = 0;
    int minus = 0;

    for (int index = 0; index < samples; index++)
    {
        XYZ point = start + (segment * ((index + 0.5) / samples));
        XYZ delta = side * offset;
        plus += IsOutside(point.X + delta.X, point.Y + delta.Y) ? 1 : 0;
        minus += IsOutside(point.X - delta.X, point.Y - delta.Y) ? 1 : 0;
    }

    return (plus, minus);
}
```

`VoteOutsideSide(Line axis, double halfWidthFt, XYZ side)` должен возвращать
`plus - minus` из того же `CountOutsideSamples`.

- [ ] **Step 3: Удалить duplicated finder sampling**

Заменить тело private `PerimeterElementFinder.IsSegmentOutside` на прямой вызов:

```csharp
private static bool IsSegmentOutside(Footprint footprint, GridFloodFill grid) =>
    grid.IsSegmentOutside(footprint.Start, footprint.End, footprint.HalfWidth);
```

Затем inline-вызвать `grid.IsSegmentOutside` в `CollectFloodCandidates` и удалить wrapper.

- [ ] **Step 4: Проверить и зафиксировать пакет**

```powershell
dotnet format whitespace RevitBIMFusion.sln --verify-no-changes --no-restore
dotnet build RevitBIMFusion.sln -c Debug.R19 -p:DeployAddin=false -p:DeployRevitAddin=false
git diff --check
git add AutoDimensionModule/Services/GridFloodFill.cs AutoDimensionModule/Services/PerimeterElementFinder.cs
git commit -m "refactor(AutoDimension): centralize exterior sampling"
```

Expected: 0 warnings, 0 errors; `PerimeterElementFinder` больше не содержит sampling loop.

---

### Task 2: Чистая contour-математика

**Files:**
- Create: `AutoDimensionTopology/PlanarContourSide.cs`
- Create: `AutoDimensionTopology/PlanarContourBuilder.cs`
- Modify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs`

**Interfaces:**
- Produces: `PlanarContourSide(TopologyPoint Origin, TopologyPoint Direction, TopologyPoint GraphStart, TopologyPoint GraphEnd)`
- Produces: `IReadOnlyList<TopologyPoint> PlanarContourBuilder.Build(IReadOnlyList<PlanarContourSide> sides, double mergeTolerance, double minimumLength)`

- [ ] **Step 1: Выполнить GitNexus impact**

Проверить upstream impact для `PerimeterContourBuilder.Build`,
`BuildFacadeContour`, `BuildAxisContour`, `MergeCollinearSides`,
`TryGetCorner`, `IsValidContour` и `HasSelfIntersection`.

- [ ] **Step 2: Создать чистый input**

```csharp
namespace AutoDimensionTopology;

/// <summary>Опорная линия стороны плоского контура.</summary>
public sealed record PlanarContourSide(
    TopologyPoint Origin,
    TopologyPoint Direction,
    TopologyPoint GraphStart,
    TopologyPoint GraphEnd);
```

- [ ] **Step 3: Перенести чистые операции**

`PlanarContourBuilder.Build` должен:

1. вернуть `[]`, если сторон меньше трёх;
2. объединить соседние коллинеарные стороны с допуском `mergeTolerance`;
3. вычислить циклические пересечения соседних support lines;
4. отклонить non-finite точки и стороны короче `minimumLength`;
5. отклонить самопересечение или обратное наложение соседних сторон;
6. вернуть ordered corner points.

Использовать `TopologyPoint.Cross`, `Dot`, `DistanceTo` и существующие операторы.
Не добавлять result wrapper, diagnostics DTO или новые options-типы.

- [ ] **Step 4: Оставить в adapter только Revit API**

В `PerimeterContourBuilder` заменить `FacadeSide` на `PlanarContourSide`.
Для facade и axis вызвать:

```csharp
IReadOnlyList<TopologyPoint> corners = PlanarContourBuilder.Build(
    sides,
    vertexTolerance,
    view.Document.Application.ShortCurveTolerance);
```

Преобразовать соседние точки в `Line.CreateBound` на `view.Origin.Z`.
Перед созданием линии сохранить проверку `XYZ.IsWithinLengthLimits`.
Удалить локальные merge, corner, closure и self-intersection helpers.

- [ ] **Step 5: Проверить и зафиксировать пакет**

```powershell
dotnet format whitespace RevitBIMFusion.sln --verify-no-changes --no-restore
dotnet build RevitBIMFusion.sln -c Debug.R23 -p:DeployAddin=false -p:DeployRevitAddin=false
git diff --check
git add AutoDimensionTopology/PlanarContourSide.cs AutoDimensionTopology/PlanarContourBuilder.cs AutoDimensionModule/Services/PerimeterContourBuilder.cs
git commit -m "refactor(AutoDimension): extract planar contour math"
```

Expected: 0 warnings, 0 errors; чистый builder не ссылается на Autodesk Revit.

---

### Task 3: Удаление тестового проекта и актуализация документации

**Files:**
- Delete: `AutoDimensionTopology.Tests/AutoDimensionTopology.Tests.csproj`
- Delete: `AutoDimensionTopology.Tests/TopologyBuilderTests.cs`
- Delete: `AutoDimensionTopology.Tests/packages.lock.json`
- Modify: `RevitBIMFusion.sln`
- Modify: `AutoDimensionModule/AGENTS.md`
- Modify: `Docs/AutoDimension.md`
- Modify: `Docs/superpowers/specs/2026-07-31-perimeter-planar-exterior-contour-design.md`
- Modify: `Docs/superpowers/specs/2026-07-31-curved-perimeter-topology-design.md`

**Interfaces:**
- Removes: solution project GUID `{965389F8-4787-4C2B-8C05-DB4C6DEED7D7}`
- Keeps: `AutoDimensionTopology/AutoDimensionTopology.csproj`

- [ ] **Step 1: Удалить test project**

Удалить три tracked-файла проекта, его project block и все строки GUID из
`ProjectConfigurationPlatforms`. После проверки абсолютного пути удалить оставшиеся
ignored `bin/obj` и пустой каталог `AutoDimensionTopology.Tests`.

- [ ] **Step 2: Удалить актуальные ссылки на тесты**

Из module guide и `Docs/AutoDimension.md` убрать ссылки на удалённый проект.
В двух historical specs добавить короткую пометку, что их testing sections отменены
спецификацией `2026-07-31-perimeter-architecture-deepening-design.md`.
Historical implementation plans не переписывать.

- [ ] **Step 3: Полная проверка**

```powershell
dotnet format whitespace RevitBIMFusion.sln --verify-no-changes --no-restore
dotnet build RevitBIMFusion.sln -c Debug.R19 -p:DeployAddin=false -p:DeployRevitAddin=false
dotnet build RevitBIMFusion.sln -c Debug.R23 -p:DeployAddin=false -p:DeployRevitAddin=false
dotnet build RevitBIMFusion.sln -c Debug.R26 -p:DeployAddin=false -p:DeployRevitAddin=false
rg -n "AutoDimensionTopology.Tests|TopologyBuilderTests|dotnet test" AutoDimensionModule Docs/AutoDimension.md RevitBIMFusion.sln
git diff --check
```

Expected: сборки проходят; поиск не находит активных ссылок на удалённый project.

- [ ] **Step 4: GitNexus и commit**

Выполнить `detect_changes({scope: "compare", base_ref: "master"})`, проверить только
AutoDimension perimeter flows и документацию, затем:

```powershell
git add -A -- AutoDimensionTopology.Tests RevitBIMFusion.sln AutoDimensionModule/AGENTS.md Docs/AutoDimension.md Docs/superpowers/specs
git commit -m "chore(AutoDimension): remove obsolete topology tests"
```

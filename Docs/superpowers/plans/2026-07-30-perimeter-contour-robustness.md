# Perimeter Contour Robustness Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Надёжнее замыкать debug-контур периметра, не срезая балконы и ниши мостами через крупные разрывы.

**Architecture:** Сохранить текущий граф осей и fallback независимых линий. Локально ужесточить мосты проверкой длины, пересечений и согласованной стороны Outside; затем исправить обход полурёбер так, чтобы неудачный старт не скрывал достижимый цикл, и принимать наружность по большинству grid-проб.

**Tech Stack:** C#, Revit API, `GridFloodFill`, GitNexus, конфигурации `Debug.R19` / `Debug.R23` / `Debug.R26`.

## Global Constraints

- Не изменять production-путь `PerimeterDimensionService.CreateChains`.
- `ContourGapBridgeMm = 1500.0`.
- Мост допустим только между коллинеарными degree-1 тупиками, не пересекает активные рёбра и имеет одну сторону, все пробы которой Outside, при нуле наружных проб с противоположной стороны.
- Неудачный обход полуребра не помечает весь локальный путь глобально посещённым.
- Наружный цикл проходит при `outsideOk > outsideFail`, где пробы взвешены длиной рёбер; среди прошедших выбирается максимальная абсолютная площадь.
- Существующий fallback независимых наружных линий сохраняется.
- Современный синтаксис C# должен собираться для net47, net48 и net8.0-windows.

---

### Task 1: Безопасные мосты через разрывы

**Files:**
- Modify: `AutoDimensionModule/Core/PlanDimensionThresholds.cs`
- Modify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs`

**Interfaces:**
- Consumes: `GridFloodFill.IsOutside`, `GridFloodFill.ProbeOffset`, `SegmentsIntersect2D`.
- Produces: `BridgeCollinearDeadEnds(ContourGraph graph, GridFloodFill outsideGrid, double maxGap, double tolerance)`.

- [x] **Step 1: Уменьшить максимальный разрыв**

```csharp
public const double ContourGapBridgeMm = 1500.0;
```

- [x] **Step 2: Передать flood-fill в поиск мостов**

```csharp
int bridgedGaps = BridgeCollinearDeadEnds(
    graph,
    outsideGrid,
    UnitManager.MmToFoot(PlanDimensionThresholds.ContourGapBridgeMm),
    vertexTolerance);
```

- [x] **Step 3: Отбрасывать мосты, пересекающие существующий граф**

Для кандидата `Line.CreateBound(left.Point, right.Point)` проверить все активные рёбра, кроме рёбер с общим `left`/`right`. Если `SegmentsIntersect2D(candidate, edgeLine, tolerance)` возвращает `true`, мост запрещён.

- [x] **Step 4: Проверять устойчивую наружную сторону**

Вдоль кандидата взять `max(1, ceil(length / outsideGrid.CellSize))` проб. На каждой пробе проверить точки по обе стороны на `outsideGrid.ProbeOffset(donorWall.Width * 0.5)`. Разрешить мост только когда все пробы одной стороны находятся в Outside, а с противоположной стороны нет ни одной; это не даёт соединить две наружные области поперёк балкона или ниши.

- [x] **Step 5: Собрать Debug.R26**

Run: `dotnet build RevitBIMFusion.sln -c Debug.R26`

Expected: `0 Error(s)`.

### Task 2: Не терять циклы после неудачного старта

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs`

**Interfaces:**
- Consumes: `TryAddFace`, `TryWalkFace`, `HalfEdgeKey`.
- Produces: замкнутые обходы, которые не скрываются предыдущим неудачным маршрутом.

- [x] **Step 1: Помечать полурёбра посещёнными только для замкнутого обхода**

```csharp
if (!localVisited.Add(currentKey))
{
    if (!currentKey.Equals(startKey))
    {
        return null;
    }

    MarkVisited(localVisited, visited);
    return oriented;
}
```

При `nextEdge is null` вернуть `null` без `MarkVisited`.

- [x] **Step 2: Принимать наружность по большинству проб**

```csharp
return (outsideOk > outsideFail, outsideOk, outsideFail);
```

- [ ] **Step 3: Проверить диагностические счётчики**

На модели `TEST_AR1_M3` повторить DIM в debug-режиме. Ожидается уменьшение `обходСбой`, появление `циклов>=1` либо сохранение fallback с `нарисовано>0`.

- [x] **Step 4: Собрать доступные конфигурации**

Run:

```powershell
dotnet build RevitBIMFusion.sln -c Debug.R23
dotnet build RevitBIMFusion.sln -c Debug.R26
```

Expected: обе сборки завершаются с `0 Error(s)`. `Debug.R19` требует установленный .NET Framework 4.7 targeting pack.

### Task 3: Документация и итоговая проверка

**Files:**
- Modify: `AutoDimensionModule/AGENTS.md`
- Modify: `Docs/AutoDimension.md`
- Modify: `Docs/superpowers/specs/2026-07-30-perimeter-debug-contour-design.md`

**Interfaces:**
- Consumes: итоговые правила мостов и выбора цикла из Tasks 1–2.
- Produces: актуальное описание алгоритма и проверяемые строки лога.

- [x] **Step 1: Зафиксировать лимит 1500 мм и проверки мостов**

Обновить таблицу `ContourGapBridgeMm` и раздел debug-контура: мост требует отсутствие пересечений и одну устойчивую Outside-сторону.

- [x] **Step 2: Зафиксировать новую семантику обхода и Outside**

Описать, что failed walk не блокирует другие старты, а цикл проходит при большинстве наружных проб.

- [x] **Step 3: Проверить diff и область влияния**

Run:

```powershell
git diff --check
```

Затем вызвать GitNexus MCP `detect_changes({ scope: "unstaged" })`.

Expected: изменены только контур, порог и соответствующая документация; production-процессы размеров не изменены.

- [x] **Step 4: Проверить форматирование**

Run:

```powershell
$env:Configuration='Debug.R26'
dotnet format whitespace RevitBIMFusion.sln --verify-no-changes --no-restore --include AutoDimensionModule/Core/PlanDimensionThresholds.cs AutoDimensionModule/Services/PerimeterContourBuilder.cs AutoDimensionModule/Services/PerimeterDimensionService.cs
```

Expected: exit code `0`.

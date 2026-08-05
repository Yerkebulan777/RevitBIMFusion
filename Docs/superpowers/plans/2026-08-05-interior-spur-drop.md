# Interior Spur Drop Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Отбрасывать interior spur (стена заходит вовнутрь помещений) до сопряжения углов, чтобы они не давали красный `Hang` и не мешали замкнутому кольцу фасада.

**Architecture:** В `WallContourRayCloser.Close` после ориентации и до `ConjugateAllPairs` — предфильтр `DropInteriorSpurs` (T у внутренности + нет L-соседа на другом торце → `Dropped`). После `BuildEdges` — страховка: hang с tip у interior → `Dropped`. Публичная сигнатура `Close` не меняется.

**Tech Stack:** C# + PolySharp, `GeometryUtils` (netstandard2.0), xUnit в `GeometryUtils.Tests`, без Revit API в тестах.

**Spec:** [`Docs/superpowers/specs/2026-08-05-interior-spur-drop-design.md`](../specs/2026-08-05-interior-spur-drop-design.md)

## Global Constraints

- Не откатывать существующие пользовательские изменения без подтверждения.
- Один синтаксис C# для всех TFM; не переписывать `arr[^1]` / ranges из‑за CS0518 — правь PolySharp в `Directory.Build.targets`.
- Перед правкой символа: `impact({target, direction: "upstream", repo: "RevitBIMFusion"})`; при HIGH/CRITICAL — стоп и предупреждение.
- Перед commit: `detect_changes({scope: "all", repo: "RevitBIMFusion"})` (или `compare` к master при регрессионном обзоре).
- Новых порогов в `DimensionThresholds` нет; допуск tip = `NaturalGap` (в тестах 500).
- Не менять `PerimeterContour`, `PerimeterDimensionService`, планарный граф, `SortCurvesContiguous`.
- Автопроверка: `dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj`; `Debug.R23` только если затронут Revit-адаптер (в этой задаче — нет).

---

## File Structure

- Modify: `GeometryUtils/WallContourRayCloser.cs` — предфильтр spur, страховка hang→dropped, хелпер «торец у торца».
- Modify: `GeometryUtils.Tests/WallContourRayCloserTests.cs` — два новых теста + регрессии существующими.
- Modify: `Docs/AutoDimension.md` — ограничения / диагностика: spur → Dropped до conjugacy.

---

### Task 1: Failing tests for interior spur

**Files:**
- Modify: `GeometryUtils.Tests/WallContourRayCloserTests.cs`
- Test: same file

**Interfaces:**
- Consumes: `WallContourRayCloser.Close(...)`, существующие пороги и `Seg` helper в тестовом классе.
- Produces: два failing-теста, фиксирующих контракт spec.

- [ ] **Step 1: Add failing test — spur dropped, not hang**

В конец `WallContourRayCloserTests` добавить:

```csharp
/// <summary>
/// Шпора внутрь: один торец у середины фасадной оси, второй свободный.
/// Должна попасть в Dropped (не Hang / не Edges), чтобы не рисоваться красной.
/// </summary>
[Fact]
public void Close_InteriorSpurIntoFacade_DroppedNotHang()
{
    // Низ фасада 0..6000; шпора из середины вверх; ещё две оси для порога ≥3.
    List<WallContourSourceSegment> segments =
    [
        Seg(1, 0, 0, 6000, 0, 1, 0),
        Seg(2, 3000, 0, 3000, 2500, 0, 1), // spur
        Seg(3, 0, 0, 0, 3000, 0, 1),
        Seg(4, 6000, 0, 6000, 3000, 0, 1)
    ];

    WallContourBuildResult result = WallContourRayCloser.Close(
        segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

    Assert.DoesNotContain(result.Edges, e => e.SourceId == 2);
    Assert.DoesNotContain(result.Hangs, h => h.SourceId == 2);
    Assert.Contains(result.Dropped, d => d.SourceId == 2);
}
```

- [ ] **Step 2: Add failing test — rectangle + spur closes without hang**

```csharp
/// <summary>
/// Прямоугольник 4×3 м + шпора в середину нижней стороны.
/// После отсева шпоры контур должен замкнуться без Hang.
/// </summary>
[Fact]
public void Close_RectangleWithInteriorSpur_ClosesWithoutHang()
{
    List<WallContourSourceSegment> segments =
    [
        Seg(1, 0, 0, 4000, 0, 1, 0),
        Seg(2, 4000, 0, 4000, 3000, 0, 1),
        Seg(3, 4000, 3000, 0, 3000, -1, 0),
        Seg(4, 0, 3000, 0, 0, 0, -1),
        Seg(5, 2000, 0, 2000, 1500, 0, 1) // spur into bottom
    ];

    WallContourBuildResult result = WallContourRayCloser.Close(
        segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

    Assert.Null(result.FailureReason);
    Assert.Empty(result.Hangs);
    Assert.Equal(4, result.Edges.Count);
    Assert.DoesNotContain(result.Edges, e => e.SourceId == 5);
    Assert.Contains(result.Dropped, d => d.SourceId == 5);
}
```

- [ ] **Step 3: Run tests — expect FAIL**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj --filter "FullyQualifiedName~Close_InteriorSpurIntoFacade_DroppedNotHang|FullyQualifiedName~Close_RectangleWithInteriorSpur_ClosesWithoutHang"
```

Expected: оба FAIL — spur сейчас в `Hangs` и/или кольцо не закрывается (`FailureReason` не null / `Hangs` не пуст).

- [ ] **Step 4: Commit tests only**

```powershell
git add GeometryUtils.Tests/WallContourRayCloserTests.cs
git commit -m "Тесты: interior spur должен Dropped, не Hang."
```

---

### Task 2: Pre-filter `DropInteriorSpurs` before conjugacy

**Files:**
- Modify: `GeometryUtils/WallContourRayCloser.cs` (метод `Close` ~21–75; новые private helpers рядом с `FindInteriorTStub`)

**Interfaces:**
- Consumes: `OrientSegments`, `FindInteriorTStub` / `IsNearSegmentInterior`, `PlanarMath`.
- Produces: `DropInteriorSpurs(...)` → `(List<OrientedSegment> kept, List<WallContourDroppedInfo> dropped)`; `Close` вызывает его до `ConjugateAllPairs`.

- [ ] **Step 1: Impact before edit**

```text
impact({target: "WallContourRayCloser.Close", direction: "upstream", repo: "RevitBIMFusion"})
```

Expected: callers в AutoDimension (`PerimeterContour`); risk LOW/MEDIUM. При HIGH/CRITICAL — стоп.

- [ ] **Step 2: Add helper — tip near another segment endpoint**

В `WallContourRayCloser` (private static), рядом с T-stub helpers:

```csharp
/// <summary>
/// Торец лежит у start/end чужой оси в пределах tolerance (L-сосед торец-в-торец).
/// </summary>
private static bool IsNearOtherEndpoint(
    TopologyPoint tip,
    IReadOnlyList<OrientedSegment> segments,
    int selfIndex,
    double tolerance,
    double minTurnSin)
{
    for (int index = 0; index < segments.Count; index++)
    {
        if (index == selfIndex)
        {
            continue;
        }

        OrientedSegment other = segments[index];

        if (Math.Abs(segments[selfIndex].Direction.Cross(other.Direction)) < minTurnSin)
        {
            continue;
        }

        if ((tip - other.Start).Length <= tolerance || (tip - other.End).Length <= tolerance)
        {
            return true;
        }
    }

    return false;
}
```

- [ ] **Step 3: Add `DropInteriorSpurs`**

```csharp
/// <summary>
/// Шпора внутрь: T у внутренности чужой оси + второй торец без L-соседа.
/// Удаляется до conjugacy, чтобы не красть углы и не становиться Hang.
/// </summary>
private static (List<OrientedSegment> Kept, List<WallContourDroppedInfo> Dropped) DropInteriorSpurs(
    IReadOnlyList<OrientedSegment> segments,
    double tipTolerance,
    double minTurnSin)
{
    var kept = new List<OrientedSegment>(segments.Count);
    var dropped = new List<WallContourDroppedInfo>();

    for (int index = 0; index < segments.Count; index++)
    {
        OrientedSegment segment = segments[index];
        InteriorTStub tStub = FindInteriorTStub(segment, segments, index, tipTolerance, minTurnSin);

        if (!tStub.AtStart && !tStub.AtEnd)
        {
            kept.Add(segment);
            continue;
        }

        TopologyPoint freeTip = tStub.AtStart && !tStub.AtEnd
            ? segment.End
            : tStub.AtEnd && !tStub.AtStart
                ? segment.Start
                : default; // оба T — тоже spur/перегородка

        bool bothT = tStub.AtStart && tStub.AtEnd;
        bool freeHasLNeighbor = !bothT
            && IsNearOtherEndpoint(freeTip, segments, index, tipTolerance, minTurnSin);

        if (bothT || !freeHasLNeighbor)
        {
            dropped.Add(new WallContourDroppedInfo(
                segment.Source.SourceId,
                $"interior spur (стена {tStub.CulpritId})"));
            continue;
        }

        // T + L на другом торце — периметральная стена с T, оставляем (BuildEdges обрежет T-конец).
        kept.Add(segment);
    }

    return (kept, dropped);
}
```

Замечание: `FindInteriorTStub` уже есть; при `bothT` ветка `freeTip = default` не используется — ок.

- [ ] **Step 4: Wire into `Close`**

После `OrientSegments` и проверки `oriented.Count < 3`, до `ConjugateAllPairs`:

```csharp
(List<OrientedSegment> withoutSpurs, List<WallContourDroppedInfo> spurDropped) =
    DropInteriorSpurs(oriented, naturalGap, minTurnSin);

if (withoutSpurs.Count < 3)
{
    return Failure(
        "меньше трёх стеновых участков после отсева interior spur",
        dropped: spurDropped);
}

CornerParams corners = ConjugateAllPairs(withoutSpurs, maxExtension, naturalGap, minTurnSin);
EdgeBuildResult built = BuildEdges(
    withoutSpurs,
    corners,
    naturalGap,
    tolerance,
    minTurnSin,
    maxParallelStubSin,
    maxParallelStubPerp);

// объединить spurDropped с built.Dropped во всех return-ветках ниже
```

Во всех успешных/частичных return добавлять `spurDropped` в начало/конец списка `Dropped` (concat). Пример:

```csharp
List<WallContourDroppedInfo> allDropped = [.. spurDropped, .. built.Dropped];
```

Обновить `closedRing` / `Failure` / success returns, чтобы `Dropped` = `allDropped`.

- [ ] **Step 5: Run Task 1 tests + full closer suite**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj --filter "FullyQualifiedName~WallContourRayCloserTests"
```

Expected: `Close_InteriorSpurIntoFacade_DroppedNotHang` и `Close_RectangleWithInteriorSpur_ClosesWithoutHang` PASS; `Close_PerimeterWallWithCornerAndTJunction_KeepsEdge` PASS; остальные без регрессий.

- [ ] **Step 6: Commit**

```powershell
git add GeometryUtils/WallContourRayCloser.cs
git commit -m "Отсев interior spur до сопряжения углов контура."
```

Перед commit: `detect_changes` — ожидаемо `WallContourRayCloser` и тесты.

---

### Task 3: Hang→Dropped safety net + docs

**Files:**
- Modify: `GeometryUtils/WallContourRayCloser.cs` (после `BuildEdges` в `Close`)
- Modify: `GeometryUtils.Tests/WallContourRayCloserTests.cs` (опциональный тест, если есть кейс не пойманный предфильтром)
- Modify: `Docs/AutoDimension.md` (абзац «Сопряжение осей» ~365; строка диагностики ~400)

**Interfaces:**
- Consumes: `built.Hangs`, `withoutSpurs`, `IsNearSegmentInterior`.
- Produces: hangs без spur-tips; доп. `Dropped`.

- [ ] **Step 1: Reclassify hang tips on interior**

После `BuildEdges`, до проверки `built.Edges.Count == 0` / `closedRing`:

```csharp
(List<WallContourHangInfo> hangs, List<WallContourDroppedInfo> hangSpurs) =
    ReclassifyInteriorHangSpurs(built.Hangs, withoutSpurs, naturalGap, minTurnSin);

List<WallContourDroppedInfo> allDropped = [.. spurDropped, .. built.Dropped, .. hangSpurs];
```

Helper:

```csharp
private static (List<WallContourHangInfo> Hangs, List<WallContourDroppedInfo> Dropped)
    ReclassifyInteriorHangSpurs(
        IReadOnlyList<WallContourHangInfo> hangs,
        IReadOnlyList<OrientedSegment> segments,
        double tipTolerance,
        double minTurnSin)
{
    var keptHangs = new List<WallContourHangInfo>();
    var dropped = new List<WallContourDroppedInfo>();
    var droppedIds = new HashSet<long>();

    foreach (WallContourHangInfo hang in hangs)
    {
        long culpritId = 0;
        bool onInterior = false;

        for (int index = 0; index < segments.Count; index++)
        {
            OrientedSegment other = segments[index];

            if (other.Source.SourceId == hang.SourceId)
            {
                continue;
            }

            // minTurnSin не применяем к hang.tip без направления hang-сегмента:
            // достаточно interior-близости к любой оставшейся оси.
            if (PlanarMath.IsNearSegmentInterior(
                    hang.EndPoint, other.Start, other.Direction, other.Length, tipTolerance))
            {
                onInterior = true;
                culpritId = other.Source.SourceId;
                break;
            }
        }

        if (!onInterior)
        {
            keptHangs.Add(hang);
            continue;
        }

        if (droppedIds.Add(hang.SourceId))
        {
            dropped.Add(new WallContourDroppedInfo(
                hang.SourceId,
                $"interior spur hang (стена {culpritId})"));
        }
    }

    return (keptHangs, dropped);
}
```

Далее в `Close` использовать `hangs` вместо `built.Hangs` для `closedRing` и return.

`closedRing`:

```csharp
bool closedRing = corners.CloseRing
    && hangs.Count == 0
    && built.Edges.Count == withoutSpurs.Count;
```

Внимание: после дропа spur `withoutSpurs.Count` меньше исходного; `CloseRing` из conjugacy считает только surviving — ок. `built.Edges.Count == withoutSpurs.Count` требует, чтобы каждый surviving дал edge; parallel-stub drop внутри `BuildEdges` может уменьшить edges — оставить как было с `oriented` → заменить на ту же семантику, что сейчас (`built.Edges.Count == oriented.Count` было до фильтра). После предфильтра сравнивать с `withoutSpurs.Count` **минус** число `built.Dropped` за этот проход, либо сохранить прежнюю формулу как `hangs.Count == 0 && corners.CloseRing && built.Edges.Count >= 3` только если текущий код ломается. **Предпочтение:** сохранить логику один-в-один:

```csharp
bool closedRing = corners.CloseRing
    && hangs.Count == 0
    && built.Edges.Count == withoutSpurs.Count - built.Dropped.Count;
```

если `BuildEdges` кладёт parallel/T drops в `built.Dropped` и не добавляет edge. Проверить по текущему `BuildEdges`: каждый index либо edge, либо dropped, либо hang-skip без edge — для hang-skip edge нет и segment не в Dropped. Тогда `Edges.Count == withoutSpurs.Count` ложно при hangs. Текущий код:

```csharp
bool closedRing = corners.CloseRing
    && built.Hangs.Count == 0
    && built.Edges.Count == oriented.Count;
```

оставить аналог с `hangs` и `withoutSpurs.Count` — при hangs edges меньше, `closedRing` false. При только Dropped в BuildEdges (T/parallel) edges < count → closedRing false даже без hang — **уже так в проде**. Не ужесточать: использовать `withoutSpurs` вместо `oriented`:

```csharp
bool closedRing = corners.CloseRing
    && hangs.Count == 0
    && built.Edges.Count == withoutSpurs.Count;
```

- [ ] **Step 2: Run full GeometryUtils.Tests**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj
```

Expected: все PASS.

- [ ] **Step 3: Update `Docs/AutoDimension.md`**

В абзаце ограничений про сопряжение осей (~строка 365) заменить фрагмент про «прочие висящие оси» так, чтобы было явно:

- interior spur (торец у внутренности чужой оси без L-соседа на другом торце) отбрасывается **до** conjugacy (`Dropped`);
- hang с tip у interior переклассифицируется в `Dropped`;
- красный hang — только разрывы фасада.

В таблице диагностики (~400) уточнить: красные = висящие оси фасада; interior spur в логе `Dropped`, не красным.

- [ ] **Step 4: detect_changes + commit**

```powershell
git add GeometryUtils/WallContourRayCloser.cs GeometryUtils.Tests/WallContourRayCloserTests.cs Docs/AutoDimension.md
git commit -m "Страховка hang→Dropped для interior spur и правка docs."
```

---

## Spec coverage (self-review)

| Spec requirement | Task |
|------------------|------|
| Предфильтр до conjugacy | Task 2 |
| Критерий T + нет L-соседа | Task 2 `DropInteriorSpurs` |
| Не участвует в conjugacy | Task 2 wire |
| Страховка hang→Dropped | Task 3 |
| Периметр L+T сохраняется | Task 2 (ветка `freeHasLNeighbor`) + существующий тест |
| Без новых порогов | Global Constraints |
| Тесты spur + rectangle | Task 1 |
| Docs | Task 3 |
| Не трогать PerimeterContour / SortCurves | Global Constraints |

Placeholder scan: нет TBD. Имена helpers согласованы между задачами.

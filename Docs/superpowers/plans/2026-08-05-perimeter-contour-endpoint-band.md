# Perimeter Contour Endpoint Band Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Замкнуть чёрный контур периметра: принимать углы с продлением до `maxExtension` через `endpointBand = min(maxExtension, length/2)` и не дропать spur, если free tip уже у фасадного L в пределах ray.

**Architecture:** Две точечные правки в `WallContourRayCloser`: (1) в `ConjugateAllPairs` заменить фиксированный `naturalGap` в `IsNearEndpoint` на per-segment `min(maxExtension, length/2)`; (2) в `DropInteriorSpurs` искать L-соседа free tip с допуском `maxExtension`. Пороги мм и публичная сигнатура `Close` не меняются.

**Tech Stack:** C# + PolySharp, `GeometryUtils` (netstandard2.0), xUnit в `GeometryUtils.Tests`, без Revit API в тестах.

**Spec:** [`Docs/superpowers/specs/2026-08-05-perimeter-contour-endpoint-band-design.md`](../specs/2026-08-05-perimeter-contour-endpoint-band-design.md)

## Global Constraints

- Не откатывать существующие пользовательские изменения без подтверждения.
- Один синтаксис C# для всех TFM; не переписывать `arr[^1]` / ranges из‑за CS0518 — правь PolySharp в `Directory.Build.targets`.
- Перед правкой символа: `impact({target, direction: "upstream", repo: "RevitBIMFusion"})`; при HIGH/CRITICAL — стоп и предупреждение.
- Перед commit: `detect_changes({scope: "all", repo: "RevitBIMFusion"})` (или `compare` к master при регрессионном обзоре).
- Не менять `DimensionThresholds`, `PerimeterContour`, `PerimeterDimensionService`, flood, room pipeline, планарный граф.
- Автопроверка: `dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23` (или конфигурация, принятая в CI для GeometryUtils).
- Коммиты только по запросу пользователя в конце задачи / батча — в шагах «Commit» готовить сообщение, но не `git commit`, пока пользователь явно не попросит (если работаешь в сессии с правилом «commit only when asked»).

---

## File Structure

- Modify: `GeometryUtils/WallContourRayCloser.cs` — `endpointBand` в conjugacy; `maxExtension` для L-соседа в `DropInteriorSpurs`.
- Modify: `GeometryUtils.Tests/WallContourRayCloserTests.cs` — новые тесты (L ~1000 мм, spur+L ~800 мм) + регрессии.
- Modify: `Docs/AutoDimension.md` — критерий торца и L-сосед spur.

---

### Task 1: Failing tests — endpoint band + spur L within ray

**Files:**
- Modify: `GeometryUtils.Tests/WallContourRayCloserTests.cs`
- Test: same file

**Interfaces:**
- Consumes: `WallContourRayCloser.Close(...)`, константы и `Seg` в тестовом классе (`MaxExtension=1500`, `NaturalGap=500`, …).
- Produces: два failing-теста по контракту spec (§ тесты 2 и 5).

- [ ] **Step 1: Add failing test — L corner with ~1000 mm extension closes**

В конец `WallContourRayCloserTests` (перед закрывающей `}` класса) добавить:

```csharp
/// <summary>
/// L-угол с продлением ~1000 мм (&gt; NaturalGap=500, &lt; MaxExtension=1500).
/// Регрессия разрыва вида TEST_AR2_M3 id=5231296: пересечение в band ray,
/// но раньше IsNearEndpoint(..., 500) отвергал угол → Hang.
/// </summary>
[Fact]
public void Close_LCornerWithThousandMmExtension_ClosesWithoutHang()
{
    // Горизонталь 0..4000 по Y=0; вертикаль x=0, y=1000..4000 (зазор tip→горизонталь = 1000).
    // Пересечение бесконечных прямых (0,0): onHoriz=0, onVert=-1000 → в пределах MaxExtension.
    List<WallContourSourceSegment> segments =
    [
        Seg(1, 0, 0, 4000, 0, 1, 0),
        Seg(2, 0, 1000, 0, 4000, 0, 1),
        Seg(3, 4000, 0, 4000, 4000, 0, 1),
        Seg(4, 0, 4000, 4000, 4000, 1, 0)
    ];

    WallContourBuildResult result = WallContourRayCloser.Close(
        segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

    Assert.Null(result.FailureReason);
    Assert.Empty(result.Hangs);
    Assert.Equal(4, result.Edges.Count);
    Assert.DoesNotContain(result.Hangs, h => h.SourceId == 2);
}
```

- [ ] **Step 2: Add failing test — spur kept when free tip has L within ray**

```csharp
/// <summary>
/// Участок с T у interior хоста, но free tip уже у торца фасадного L на ~800 мм
/// (&gt; NaturalGap, ≤ MaxExtension) — не Dropped как spur; участвует в conjugacy.
/// </summary>
[Fact]
public void Close_SpurCandidateWithFreeTipNearLWithinRay_KeptNotDropped()
{
    // Хост фасада низ: (0,0)..(6000,0). Кандидат: (3000,0)..(3000,2500) — start на interior хоста.
    // Free tip (3000,2500) в 800 мм от торца боковой оси (3000,3300)..(3000,5000) — wait: коллинеарно.
    // Нужен L: боковая ось горизонтальная tip-в-tip с free tip на расстоянии 800.
    // Кандидат id=2: (2000,0)..(2000,2000) — start T на низ. Free tip (2000,2000).
    // L-сосед id=5: (2000,2800)..(5000,2800) — торец (2000,2800) в 800 мм от free tip.
    // Ещё фасад: лево/право/верх, чтобы после keep можно было собрать стороны.
    List<WallContourSourceSegment> segments =
    [
        Seg(1, 0, 0, 6000, 0, 1, 0),           // низ (хост T)
        Seg(2, 2000, 0, 2000, 2000, 0, 1),      // кандидат: T start + free end
        Seg(5, 2000, 2800, 5000, 2800, 1, 0),   // L-сосед free tip на 800 мм
        Seg(3, 0, 0, 0, 4000, 0, 1),
        Seg(4, 6000, 0, 6000, 4000, 0, 1),
        Seg(6, 0, 4000, 6000, 4000, 1, 0)
    ];

    WallContourBuildResult result = WallContourRayCloser.Close(
        segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

    Assert.DoesNotContain(result.Dropped, d => d.SourceId == 2 && d.Reason.StartsWith("interior spur", StringComparison.Ordinal));
    // id=2 не обязан дать Edge (может Hang на одном конце), но не Spur-Dropped.
    Assert.True(
        result.Edges.Any(e => e.SourceId == 2) || result.Hangs.Any(h => h.SourceId == 2),
        "id=2 должен остаться в Edges или Hangs, не только исчезнуть как Dropped spur");
}
```

- [ ] **Step 3: Run tests — expect FAIL**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj --filter "FullyQualifiedName~Close_LCornerWithThousandMmExtension_ClosesWithoutHang|FullyQualifiedName~Close_SpurCandidateWithFreeTipNearLWithinRay_KeptNotDropped" -v n
```

Expected: оба FAIL (Hang / Dropped spur / FailureReason не null — текущее поведение).

- [ ] **Step 4: Commit (только если пользователь просит)**

```text
test: failing cases for endpoint band and spur L within ray
```

---

### Task 2: Conjugacy `endpointBand`

**Files:**
- Modify: `GeometryUtils/WallContourRayCloser.cs` (`Close` call site ~57, `ConjugateAllPairs` ~116–183)
- Test: `GeometryUtils.Tests/WallContourRayCloserTests.cs` (тест из Task 1 Step 1)

**Interfaces:**
- Consumes: `PlanarMath.IsNearEndpoint`, `PlanarMath.IsWithinSegmentBand`, `maxExtension`.
- Produces: `ConjugateAllPairs(segments, maxExtension, minTurnSin)` без `endpointTolerance`/`naturalGap`; per-pair проверка с `EndpointBand(length, maxExtension)`.

- [ ] **Step 1: GitNexus impact**

```text
impact({ target: "ConjugateAllPairs", direction: "upstream", repo: "RevitBIMFusion" })
impact({ target: "Close", direction: "upstream", repo: "RevitBIMFusion" })
```

При HIGH/CRITICAL — стоп и предупреждение пользователю. Ожидаемо: callers в основном `Close` / тесты / `PerimeterContour`.

- [ ] **Step 2: Change `Close` to call conjugacy without naturalGap as endpoint band**

В `Close` заменить:

```csharp
CornerParams corners = ConjugateAllPairs(withoutSpurs, maxExtension, naturalGap, minTurnSin);
```

на:

```csharp
CornerParams corners = ConjugateAllPairs(withoutSpurs, maxExtension, minTurnSin);
```

- [ ] **Step 3: Rewrite `ConjugateAllPairs` endpoint check**

Заменить сигнатуру и тело проверки торца:

```csharp
private static CornerParams ConjugateAllPairs(
    IReadOnlyList<OrientedSegment> segments,
    double maxExtension,
    double minTurnSin)
{
    // ... существующий цикл пар без изменений до IsNearEndpoint ...

                if (!PlanarMath.IsWithinSegmentBand(onLeft, left.Length, maxExtension)
                    || !PlanarMath.IsWithinSegmentBand(onRight, right.Length, maxExtension))
                {
                    continue;
                }

                // Полоса торца: min(ray, L/2) — не naturalGap.
                // Иначе продление 500..maxExtension отвергается как mid-T; на длинных стенах середина остаётся mid.
                double leftBand = EndpointBand(left.Length, maxExtension);
                double rightBand = EndpointBand(right.Length, maxExtension);

                if (!PlanarMath.IsNearEndpoint(onLeft, left.Length, leftBand)
                    || !PlanarMath.IsNearEndpoint(onRight, right.Length, rightBand))
                {
                    continue;
                }

                TryAssignEndpoint(leftIndex, onLeft, left.Length, startParam, endParam, startDistance, endDistance);
                TryAssignEndpoint(rightIndex, onRight, right.Length, startParam, endParam, startDistance, endDistance);
    // ...
}

private static double EndpointBand(double length, double maxExtension) =>
    Math.Min(maxExtension, length * 0.5);
```

Удалить параметр `endpointTolerance` / комментарий про «endpointTolerance (naturalGap), не maxExtension».

- [ ] **Step 4: Run L-corner test + full closer suite**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj --filter "FullyQualifiedName~WallContourRayCloserTests" -v n
```

Expected: `Close_LCornerWithThousandMmExtension_ClosesWithoutHang` PASS; существующие (прямоугольник, T-stub mid, perimeter+T, column spur, parallel stub) PASS. Spur-L тест из Task 1 может ещё FAIL — это Task 3.

- [ ] **Step 5: Commit message (по запросу пользователя)**

```text
fix(contour): endpoint band min(ray, L/2) for conjugacy corners
```

---

### Task 3: Spur free-tip L neighbor uses `maxExtension`

**Files:**
- Modify: `GeometryUtils/WallContourRayCloser.cs` (`Close` ~47–48, `DropInteriorSpurs` ~351–392)
- Test: `GeometryUtils.Tests/WallContourRayCloserTests.cs` (тест Step 2 Task 1)

**Interfaces:**
- Consumes: `IsNearOtherEndpoint`, `FindInteriorTStub` (tip = `naturalGap`), `maxExtension`.
- Produces: `DropInteriorSpurs(segments, tipTolerance, maxExtension, minTurnSin)` — L-check на `maxExtension`.

- [ ] **Step 1: GitNexus impact**

```text
impact({ target: "DropInteriorSpurs", direction: "upstream", repo: "RevitBIMFusion" })
```

- [ ] **Step 2: Pass `maxExtension` into `DropInteriorSpurs`**

В `Close`:

```csharp
(List<OrientedSegment> withoutSpurs, List<WallContourDroppedInfo> spurDropped) =
    DropInteriorSpurs(oriented, naturalGap, maxExtension, minTurnSin);
```

Сигнатура:

```csharp
private static (List<OrientedSegment> Kept, List<WallContourDroppedInfo> Dropped) DropInteriorSpurs(
    IReadOnlyList<OrientedSegment> segments,
    double tipTolerance,
    double maxExtension,
    double minTurnSin)
```

`FindInteriorTStub(..., tipTolerance, ...)` — без изменений (500 мм).

Заменить проверку L:

```csharp
bool freeHasLNeighbor = !bothT
    && IsNearOtherEndpoint(freeTip, segments, index, maxExtension, minTurnSin);
```

`ReclassifyInteriorHangSpurs` и его вызов `IsNearOtherEndpoint(..., tipTolerance, ...)` **не** менять (spec: Hang/Dropped страховка на 500 мм).

- [ ] **Step 3: Run full GeometryUtils.Tests**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -v n
```

Expected: все PASS, включая `Close_SpurCandidateWithFreeTipNearLWithinRay_KeptNotDropped` и `Close_InteriorSpurIntoFacade_DroppedNotHang` / `Close_RectangleWithInteriorSpur_ClosesWithoutHang` / `Close_ColumnSpurPastHostEnd_DroppedNotHang`.

- [ ] **Step 4: Commit message (по запросу пользователя)**

```text
fix(contour): keep spur candidates with free tip L within ray
```

---

### Task 4: Docs + short-wall / mid-T regression sanity

**Files:**
- Modify: `Docs/AutoDimension.md` (блок «Ограничения» ~365, таблица порогов ~335 при необходимости одной фразы)
- Modify: `GeometryUtils.Tests/WallContourRayCloserTests.cs` (опциональный явный mid-T на длинной оси — уже есть `Close_TJunctionAtInterior_StubFilteredOut`; если PASS — новый тест не обязателен)
- Test: полный suite

**Interfaces:**
- Consumes: поведение Tasks 2–3.
- Produces: актуальная документация критерия торца.

- [ ] **Step 1: Update `Docs/AutoDimension.md`**

В абзаце «Сопряжение осей» заменить фрагмент про торец:

Было (смысл): для «торца» — `ContourCollinearPerpMm`, не `ContourRayMaxExtensionMm`…

Стало:

```text
пересечение принимается только если обе оси попадают у своих торцов в полосе
`min(ContourRayMaxExtensionMm, длина/2)` (T в середине длинной оси отбрасывается;
`ContourCollinearPerpMm` остаётся для merge Δperp, natural-статистики, tip interior / spur tip);
L-сосед free tip при отсеве interior spur — в пределах `ContourRayMaxExtensionMm`
```

В таблице порогов для `ContourCollinearPerpMm` уточнить: больше не «порог торца conjugacy», а Δperp merge + natural + spur tip.

В диагностике при необходимости одна строка: разрыв 500–ray → смотреть conjugacy endpoint band / spur L, не только flood.

- [ ] **Step 2: Run full test suite again**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -v n
```

Expected: PASS.

- [ ] **Step 3: GitNexus detect_changes before any commit**

```text
detect_changes({ scope: "all", repo: "RevitBIMFusion" })
```

Убедиться, что затронуты ожидаемые символы (`ConjugateAllPairs`, `DropInteriorSpurs`, `Close`, тесты, docs).

- [ ] **Step 4: Manual check (человек в Revit)**

На виде `02 Этаж_+3,300_(*Кладочный)` / TEST_AR2_M3: Auto Dimension → в логе нет `контур не замкнулся` или Hang только при зазоре &gt; 1500 мм; чёрный контур без красных разрывов 500–1500 мм.

- [ ] **Step 5: Commit message (по запросу пользователя)**

```text
docs: conjugacy endpoint band and spur L within ray
```

---

## Self-Review (plan vs spec)

| Spec requirement | Task |
|------------------|------|
| `endpointBand = min(maxExtension, length/2)` в conjugacy | Task 2 |
| `naturalGap` не endpointTolerance conjugacy | Task 2 |
| L-сосед spur на `maxExtension` | Task 3 |
| Interior T tip остаётся 500 | Task 3 (явно) |
| `ReclassifyInteriorHangSpurs` без смены порога | Task 3 (явно не трогать) |
| Тест L ~1000 мм | Task 1 |
| Тест spur+L ~800 мм | Task 1 / 3 |
| Регрессии T mid, rectangle, column, parallel | Task 2–3 suite |
| Docs AutoDimension | Task 4 |
| Не менять DimensionThresholds / PerimeterContour | Global Constraints |
| Вне скоупа hang→hang / поднятие мм | не в задачах |

Placeholder scan: нет TBD. Сигнатуры согласованы между Task 2 и 3.

# Hang→spur L Align Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Не переклассифицировать фасадный Hang в `interior spur hang`, если второй торец уже у L в пределах ray; убрать ложный `ValidButUnassigned`, когда валидный угол относится к другому tip.

**Architecture:** В `ReclassifyInteriorHangSpurs` передать `maxExtension` и проверять L второго торца анизотропно (как `DropInteriorSpurs`). В `DiagnoseConjugacyReject` учитывать висящий tip. Пороги мм и публичная `Close` не меняются.

**Tech Stack:** C# + PolySharp, `GeometryUtils` (netstandard2.0), xUnit в `GeometryUtils.Tests`, без Revit API в тестах.

**Spec:** [`Docs/superpowers/specs/2026-08-05-hang-spur-l-align-design.md`](../specs/2026-08-05-hang-spur-l-align-design.md)

## Global Constraints

- Не откатывать существующие пользовательские изменения без подтверждения.
- Один синтаксис C# для всех TFM; не переписывать `arr[^1]` / ranges из‑за CS0518 — правь PolySharp в `Directory.Build.targets`.
- Перед правкой символа: `impact({target, direction: "upstream", repo: "RevitBIMFusion"})`; при HIGH/CRITICAL — стоп и предупреждение.
- Перед commit: `detect_changes({scope: "all", repo: "RevitBIMFusion"})`.
- Не менять `DimensionThresholds`, conjugacy/`TryAssignEndpoint`, `DropInteriorSpurs` (кроме вызова reclassify), flood, room pipeline, планарный граф.
- Автопроверка: `dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~WallContourRayCloserTests"`.
- Коммиты только по явному запросу пользователя — в шагах «Commit» готовить сообщение, не вызывать `git commit`, пока пользователь не попросит.

---

## File Structure

- Modify: `GeometryUtils/WallContourRayCloser.cs` — `maxExtension` в reclassify; анизотропный L; tip-aware diagnose.
- Modify: `GeometryUtils.Tests/WallContourRayCloserTests.cs` — новые кейсы + регрессии.
- Modify: `Docs/AutoDimension.md` — hang→spur L = ray + 500 вдоль; tip-aware Hang.

---

### Task 1: Failing tests — hang kept when other tip has L within ray + tip-aware reject

**Files:**
- Modify: `GeometryUtils.Tests/WallContourRayCloserTests.cs`
- Test: same file

**Interfaces:**
- Consumes: `WallContourRayCloser.Close(...)`, константы и `Seg` в тестовом классе (`MaxExtension=1500`, `NaturalGap=500`, …), `WallContourHangRejectKind`.
- Produces: два failing-теста по контракту spec (§ тесты 1 и 3).

- [ ] **Step 1: Add failing test — hang kept when other tip has L ~800 mm**

В конец `WallContourRayCloserTests` (перед закрывающей `}` класса) добавить:

```csharp
/// <summary>
/// Tip «мимо» короткого хоста (как column past host) → Hang, но второй tip уже у L на ~800 мм
/// (&gt; NaturalGap, ≤ MaxExtension). Не Dropped как interior spur hang.
/// Регрессия TEST_AR2_M3 id=5375771 после endpoint-band.
/// </summary>
[Fact]
public void Close_HangWithOtherTipNearLWithinRay_KeptAsHangNotSpurDropped()
{
    // Хост 0..1000 по X. Кандидат id=10: tip start (1600,500) мимо хоста (Δperp=500, вылет 600).
    // End (1600,3000); L id=5: (1600,3800)..(5000,3800) — торец в 800 мм от end.
    // Conjugacy закроет end с id=5; start останется Hang. Reclassify не должен → Dropped.
    List<WallContourSourceSegment> segments =
    [
        Seg(1, 0, 0, 1000, 0, 1, 0),
        Seg(10, 1600, 500, 1600, 3000, 0, 1),
        Seg(5, 1600, 3800, 5000, 3800, 1, 0),
        Seg(2, 4000, 0, 4000, 3000, 0, 1),
        Seg(3, 4000, 3000, 0, 3000, -1, 0),
        Seg(4, 0, 3000, 0, 0, 0, -1)
    ];

    WallContourBuildResult result = WallContourRayCloser.Close(
        segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

    Assert.DoesNotContain(
        result.Dropped,
        d => d.SourceId == 10 && d.Reason.StartsWith("interior spur hang", StringComparison.Ordinal));
    Assert.Contains(result.Hangs, h => h.SourceId == 10 && h.IsStartEnd);
}
```

- [ ] **Step 2: Add failing test — ValidButUnassigned only for hanging tip**

```csharp
/// <summary>
/// Ближайшая непараллельная ось даёт валидный угол у противоположного tip —
/// RejectKind висящего tip не ValidButUnassigned.
/// </summary>
[Fact]
public void Close_HangDiagnose_ValidCornerAtOtherTip_NotValidButUnassigned()
{
    // Низ id=1: 0..4000. Вертикаль id=2: (1000,1000)..(1000,4000) —
    // пересечение с низом в (1000,0): onVert=-1000 (у start вертикали), onHoriz=1000.
    // Start вертикали висит геометрически выше низа; end сопрягается с верхом.
    // Hang на start: ближайший низ даёт угол у start param=-1000, не у end.
    // Контрольный кейс: id=2 start hang; если diagnose смотрит «пара валидна» без tip —
    // может ошибочно сказать ValidButUnassigned при другом соседе.
    // Геометрия: длинная вертикаль с Hang на end; ближайшая ось пересекается у start.
    List<WallContourSourceSegment> segments =
    [
        Seg(1, 0, 0, 8000, 0, 1, 0),                 // низ
        Seg(2, 2000, 0, 2000, 2500, 0, 1),            // вертикаль: start на низу, end свободен
        Seg(3, 8000, 0, 8000, 4000, 0, 1),
        Seg(4, 0, 4000, 8000, 4000, 1, 0),
        Seg(5, 0, 0, 0, 4000, 0, 1)
    ];

    WallContourBuildResult result = WallContourRayCloser.Close(
        segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

    // End id=2 висит (нет L у (2000,2500) в ray к торцу чужой оси с |sin|).
    WallContourHangInfo? hang = result.Hangs.FirstOrDefault(h => h.SourceId == 2 && !h.IsStartEnd);
    Assert.NotNull(hang);
    Assert.NotEqual(WallContourHangRejectKind.ValidButUnassigned, hang!.RejectKind);
}
```

Если на текущем коде кейс Step 2 уже PASS (RejectKind ≠ ValidButUnassigned) — оставить как characterization; тогда «failing» относится к Step 1. Если Step 2 PASS и Step 1 FAIL — Task 1 ок.

- [ ] **Step 3: Run tests — expect Step 1 FAIL**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~Close_HangWithOtherTipNearLWithinRay_KeptAsHangNotSpurDropped|FullyQualifiedName~Close_HangDiagnose_ValidCornerAtOtherTip_NotValidButUnassigned"
```

Expected: `Close_HangWithOtherTipNearLWithinRay_KeptAsHangNotSpurDropped` **FAIL** (id=10 в Dropped как `interior spur hang`). Step 2 — FAIL или PASS (characterization).

- [ ] **Step 4: Commit message ready (do not commit unless user asks)**

```
test(contour): fail hang kept when other tip has L within ray
```

---

### Task 2: ReclassifyInteriorHangSpurs — anisotropic L with maxExtension

**Files:**
- Modify: `GeometryUtils/WallContourRayCloser.cs` (`Close` ~68–69; `ReclassifyInteriorHangSpurs` ~422–517)
- Test: `GeometryUtils.Tests/WallContourRayCloserTests.cs` (тест Task 1 Step 1)

**Interfaces:**
- Consumes: `IsNearOtherEndpoint(..., tolerance, minTurnSin, alongEndpointTolerance)`.
- Produces: `ReclassifyInteriorHangSpurs(..., tipTolerance, maxExtension, minTurnSin)` — L второго торца = ray / 500.

- [ ] **Step 1: impact before edit**

```
impact({target: "ReclassifyInteriorHangSpurs", direction: "upstream", repo: "RevitBIMFusion", file_path: "GeometryUtils/WallContourRayCloser.cs"})
```

Ожидание: LOW/MEDIUM (private, только `Close`). При HIGH/CRITICAL — стоп.

- [ ] **Step 2: Pass maxExtension from Close**

В `Close` заменить вызов:

```csharp
(List<WallContourHangInfo> hangs, List<WallContourDroppedInfo> hangSpurs) =
    ReclassifyInteriorHangSpurs(built.Hangs, withoutSpurs, naturalGap, maxExtension, minTurnSin);
```

- [ ] **Step 3: Update ReclassifyInteriorHangSpurs signature and L check**

```csharp
private static (List<WallContourHangInfo> Hangs, List<WallContourDroppedInfo> Dropped)
    ReclassifyInteriorHangSpurs(
        IReadOnlyList<WallContourHangInfo> hangs,
        IReadOnlyList<OrientedSegment> segments,
        double tipTolerance,
        double maxExtension,
        double minTurnSin)
{
    // ... existing setup ...

    TopologyPoint otherTip = hang.IsStartEnd ? self.End : self.Start;

    // Как DropInteriorSpurs free tip: евклид ≤ ray, вдоль ≤ tipTolerance.
    if (IsNearOtherEndpoint(
            otherTip,
            segments,
            selfIndex,
            tolerance: maxExtension,
            minTurnSin: minTurnSin,
            alongEndpointTolerance: tipTolerance))
    {
        keptHangs.Add(hang);
        continue;
    }

    // ... rest unchanged (onHost / DistanceToLine / Dropped) ...
}
```

Обновить XML-doc метода: L второго торца анизотропно (ray / naturalGap).

- [ ] **Step 4: Run Task 1 Step 1 test + column regression**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~Close_HangWithOtherTipNearLWithinRay_KeptAsHangNotSpurDropped|FullyQualifiedName~Close_ColumnSpurPastHostEnd_DroppedNotHang|FullyQualifiedName~Close_FourAxisRectangle_ReturnsClosedRing"
```

Expected: все **PASS** (column past host без L на втором tip по-прежнему Dropped).

- [ ] **Step 5: Commit message ready (do not commit unless user asks)**

```
fix(contour): keep hang when other tip has L within ray
```

---

### Task 3: Tip-aware DiagnoseConjugacyReject

**Files:**
- Modify: `GeometryUtils/WallContourRayCloser.cs` (`Hang` ~654–692; `DiagnoseConjugacyReject` ~697–738)
- Test: `GeometryUtils.Tests/WallContourRayCloserTests.cs` (тест Task 1 Step 2)

**Interfaces:**
- Consumes: `PlanarMath.IsNearEndpoint`, `PlanarMath.IsWithinSegmentBand`.
- Produces: `DiagnoseConjugacyReject(self, other, maxExtension, hangingIsStart)` — `ValidButUnassigned` только если hit ближе к висящему tip.

- [ ] **Step 1: impact**

```
impact({target: "DiagnoseConjugacyReject", direction: "upstream", repo: "RevitBIMFusion", file_path: "GeometryUtils/WallContourRayCloser.cs"})
```

- [ ] **Step 2: Tip-aware diagnose**

Заменить `DiagnoseConjugacyReject` и вызов из `Hang`:

```csharp
(WallContourHangRejectKind kind, double? selfAlong, double? otherAlong) =
    DiagnoseConjugacyReject(segment, nearest, maxExtension, hangingIsStart: isStart);

// ...

private static (WallContourHangRejectKind Kind, double? SelfAlong, double? OtherAlong) DiagnoseConjugacyReject(
    OrientedSegment self,
    OrientedSegment other,
    double maxExtension,
    bool hangingIsStart)
{
    TopologyPoint? hit = PlanarMath.LineIntersection(
        self.Start,
        self.Vector,
        other.Start,
        other.Vector,
        ParallelEpsilon);

    if (hit is null)
    {
        return (WallContourHangRejectKind.NoIntersection, null, null);
    }

    double onSelf = (hit.Value - self.Start).Dot(self.Direction);
    double onOther = (hit.Value - other.Start).Dot(other.Direction);

    if (!PlanarMath.IsWithinSegmentBand(onSelf, self.Length, maxExtension))
    {
        return (WallContourHangRejectKind.SelfOutsideBand, onSelf, onOther);
    }

    if (!PlanarMath.IsWithinSegmentBand(onOther, other.Length, maxExtension))
    {
        return (WallContourHangRejectKind.OtherOutsideBand, onSelf, onOther);
    }

    if (!PlanarMath.IsNearEndpoint(onSelf, self.Length, maxExtension))
    {
        return (WallContourHangRejectKind.SelfNotEndpoint, onSelf, onOther);
    }

    if (!PlanarMath.IsNearEndpoint(onOther, other.Length, maxExtension))
    {
        return (WallContourHangRejectKind.OtherNotEndpoint, onSelf, onOther);
    }

    // Угол валиден для пары, но относится к противоположному tip — не ValidButUnassigned.
    double toStart = Math.Abs(onSelf);
    double toEnd = Math.Abs(onSelf - self.Length);
    bool hitNearHangingTip = hangingIsStart ? toStart <= toEnd : toEnd <= toStart;

    if (!hitNearHangingTip)
    {
        return (WallContourHangRejectKind.SelfNotEndpoint, onSelf, onOther);
    }

    return (WallContourHangRejectKind.ValidButUnassigned, onSelf, onOther);
}
```

- [ ] **Step 3: Adjust Step 2 test if geometry does not hang**

Если `Close_HangDiagnose_ValidCornerAtOtherTip_NotValidButUnassigned` не даёт Hang на id=2 end — упростить геометрию до минимального набора, где `result.Hangs` содержит нужный tip, и проверить `RejectKind`. Допустимо assert через единственный Hang id=2.

- [ ] **Step 4: Run full WallContourRayCloserTests**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~WallContourRayCloserTests"
```

Expected: все **PASS**.

- [ ] **Step 5: Commit message ready (do not commit unless user asks)**

```
fix(contour): tip-aware hang conjugacy reject diagnose
```

---

### Task 4: Docs + regression sweep

**Files:**
- Modify: `Docs/AutoDimension.md` (блок «Ограничения» / сопряжение осей ~365; диагностика ~400)
- Test: full `WallContourRayCloserTests`

**Interfaces:**
- Consumes: поведение Tasks 2–3.
- Produces: актуальная документация hang→spur L.

- [ ] **Step 1: Update AutoDimension.md**

В абзаце про сопряжение осей после фразы про L-сосед free tip при отсеве interior spur добавить:

```text
hang→spur (`ReclassifyInteriorHangSpurs`): L на втором торце — тот же анизотропный критерий
(евклид ≤ ContourRayMaxExtensionMm, вдоль ≤ ContourCollinearPerpMm); иначе tip на host /
DistanceToLine ≤ 500 → Dropped. Hang WRN: ValidButUnassigned только если hit ближе к висящему tip.
```

В таблице диагностики «Частичный / красный контур» уточнить: `ValidButUnassigned` = угол для этого tip не назначен (не «валиден у другого tip»).

- [ ] **Step 2: Run full closer tests**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~WallContourRayCloserTests"
```

Expected: PASS.

- [ ] **Step 3: detect_changes before any commit**

```
detect_changes({scope: "all", repo: "RevitBIMFusion"})
```

Ожидаемо: `WallContourRayCloser`, тесты, docs. Неожиданные flows — разобрать.

- [ ] **Step 4: Manual check on TEST_AR2_M3 (human)**

Ribbon Auto Dimension на виде этажа: в логе нет `interior spur hang` для фасада с L в ray; ideally нет `контур не замкнулся`, либо Hang только при зазоре > 1500 мм.

- [ ] **Step 5: Commit message ready (do not commit unless user asks)**

```
docs(contour): hang-spur L align with DropInteriorSpurs
```

---

## Spec coverage (self-review)

| Spec | Task |
|------|------|
| L в Reclassify = ray / 500 | Task 2 |
| Tip-aware ValidButUnassigned | Task 3 |
| Тест Hang+L ~800 | Task 1 Step 1 |
| Тест чистый spur hang / column | Task 2 Step 4 (регрессия) |
| Тест tip-aware reject | Task 1 Step 2 + Task 3 |
| Docs AutoDimension | Task 4 |
| Не менять пороги / conjugacy / DropInteriorSpurs logic | Global + Tasks 2–3 |
| Критерий M3 | Task 4 Step 4 |

## Вне скоупа (не делать)

- Tip-scoped conjugacy / подход 2.
- Hang→hang bridge.
- Поднятие порогов мм.
- Планарный граф / Revit UI-тест.

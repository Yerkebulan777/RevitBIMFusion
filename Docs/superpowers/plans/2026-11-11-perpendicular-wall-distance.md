# Учёт расстояния до перпендикулярных стен в OwnWallMaxMm: Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Включить перпендикулярные стены в проверку `DimensionThresholds.OwnWallMaxMm` (1500 мм) в `PlanWallAxes.FindOwnWallBeyondLimit`, измеряя расстояние от ближайшего торца оси стены до размерной линии и считая зазор нулевым при пересечении.

**Architecture:** В `PlanWallAxes.FindOwnWallBeyondLimit` добавить ветку для стен, параллельных `shiftNormal` (`SegmentMergePredicate.AreParallel(shiftNormal, wall.Direction)`). Если размерная линия пересекает диапазон проекции стены на `shiftNormal`, зазор принимается равным 0; если находится за торцом — зазор равен расстоянию от ближайшего торца до размерной линии. Наклонные/диагональные стены пропускаются.

**Tech Stack:** C# 14 / .NET 8 (xUnit тесты), .NET 48 / net8.0-windows (Revit API).

**Spec:** `Docs/superpowers/specs/2026-11-11-perpendicular-wall-distance-design.md`

## Global Constraints

- Порог расстояния: `DimensionThresholds.OwnWallMaxMm` (1500.0 мм, при встречных нормалях 750.0 мм).
- Пересечение размера с перпендикулярной стеной даёт `gap = 0`.
- Неортогональные (диагональные) стены игнорируются (`continue;`).
- Все 2497 существующих тестов `AutoDimensionModule.Tests` должны проходить без регрессий.
- Стиль кода: clear → simple → efficient (`STYLEGUIDE.md`).

## Review Focus

1. **Размер пересекает отрезок перпендикулярной стены:** `gap = 0`, проверка всегда пройдена.
2. **Размер отходит за торец стены $\le 1500$ мм:** `gap <= limitMm`, проверка пройдена.
3. **Размер отходит за торец стены $> 1500$ мм:** `gap > limitMm`, возвращается `(wall, gap)`.
4. **Встречные нормали (`shiftOpposes = true`):** `limitMm = 750 мм`, отступ 900 мм блокируется.
5. **Диагональные стены:** игнорируются, не вызывают ложных срабатываний.

---

### Task 1: Расчёт зазора до перпендикулярных стен в `PlanWallAxes.FindOwnWallBeyondLimit`

**Files:**

- Modify: `AutoDimensionModule/Services/PlanWallAxes.cs:21-38`
- Test: `AutoDimensionModule.Tests/PlanWallAxesTests.cs`

**Interfaces:**

- Produces: `PlanWallAxes.FindOwnWallBeyondLimit(IEnumerable<Axis> ownWalls, XYZ shiftNormal, double newPerp, double limitMm) -> (Axis Wall, double Gap)?`

- [ ] **Step 1: Написать failing unit-тесты на проверку перпендикулярных стен**

Добавить в `PlanWallAxesTests.cs` тесты:

- `FindOwnWallBeyondLimit_PerpendicularWallCrossing_HasZeroGap`
- `FindOwnWallBeyondLimit_PerpendicularWallWithinLimit_ReturnsNull`
- `FindOwnWallBeyondLimit_PerpendicularWallBeyondLimit_ReturnsWallAndGap`
- `FindOwnWallBeyondLimit_DiagonalWall_IsIgnored`

```csharp
[Fact]
public void FindOwnWallBeyondLimit_PerpendicularWallCrossing_HasZeroGap()
{
    // Размер горизонтальный (нормаль (0,1,0), newPerp = 2000 мм)
    // Стена вертикальная от Y = 0 до Y = 4000 мм (пересекает newPerp = 2000 мм)
    var wall = new PlanWallAxes.Axis(new XYZ(5, 0, 0), new XYZ(0, 1, 0), UnitManager.MmToFoot(4000), 0, 101);
    var hit = PlanWallAxes.FindOwnWallBeyondLimit([wall], new XYZ(0, 1, 0), UnitManager.MmToFoot(2000), 1500);
    Assert.Null(hit);
}

[Fact]
public void FindOwnWallBeyondLimit_PerpendicularWallWithinLimit_ReturnsNull()
{
    // Размер на Y = 3000 мм, стена от Y = 0 до Y = 2000 мм (торец на 2000, зазор 1000 мм <= 1500)
    var wall = new PlanWallAxes.Axis(new XYZ(5, 0, 0), new XYZ(0, 1, 0), UnitManager.MmToFoot(2000), 0, 102);
    var hit = PlanWallAxes.FindOwnWallBeyondLimit([wall], new XYZ(0, 1, 0), UnitManager.MmToFoot(3000), 1500);
    Assert.Null(hit);
}

[Fact]
public void FindOwnWallBeyondLimit_PerpendicularWallBeyondLimit_ReturnsWallAndGap()
{
    // Размер на Y = 4000 мм, стена от Y = 0 до Y = 2000 мм (торец на 2000, зазор 2000 мм > 1500)
    var wall = new PlanWallAxes.Axis(new XYZ(5, 0, 0), new XYZ(0, 1, 0), UnitManager.MmToFoot(2000), 0, 103);
    var hit = PlanWallAxes.FindOwnWallBeyondLimit([wall], new XYZ(0, 1, 0), UnitManager.MmToFoot(4000), 1500);
    Assert.NotNull(hit);
    Assert.Equal(103L, hit.Value.Wall.HostId);
    Assert.Equal(2000, UnitManager.FootToWholeMm(hit.Value.Gap));
}

[Fact]
public void FindOwnWallBeyondLimit_DiagonalWall_IsIgnored()
{
    // Диагональная стена
    var wall = new PlanWallAxes.Axis(new XYZ(0, 0, 0), new XYZ(1, 1, 0).Normalize(), UnitManager.MmToFoot(5000), 0, 104);
    var hit = PlanWallAxes.FindOwnWallBeyondLimit([wall], new XYZ(0, 1, 0), UnitManager.MmToFoot(4000), 1500);
    Assert.Null(hit);
}
```

- [ ] **Step 2: Запустить тесты и убедиться, что тест `FindOwnWallBeyondLimit_PerpendicularWallBeyondLimit_ReturnsWallAndGap` падает**

Run: `dotnet test ../AutoDimensionModule.Tests --filter "FullyQualifiedName~FindOwnWallBeyondLimit_Perpendicular"`
Expected: FAIL (возвращает `null`, так как перпендикулярная стена сейчас пропускается).

- [ ] **Step 3: Реализовать поддержку перпендикулярных стен в `PlanWallAxes.FindOwnWallBeyondLimit`**

Обновить метод в `AutoDimensionModule/Services/PlanWallAxes.cs`:

```csharp
internal static (Axis Wall, double Gap)? FindOwnWallBeyondLimit(IEnumerable<Axis> ownWalls, XYZ shiftNormal, double newPerp, double limitMm)
{
    foreach (Axis wall in ownWalls)
    {
        double gap;
        if (SegmentMergePredicate.ArePerpendicular(shiftNormal, wall.Direction))
        {
            gap = Math.Abs(newPerp - wall.Start.DotProduct(shiftNormal));
        }
        else if (SegmentMergePredicate.AreParallel(shiftNormal, wall.Direction))
        {
            double p1 = wall.Start.DotProduct(shiftNormal);
            double p2 = wall.End.DotProduct(shiftNormal);
            double min = Math.Min(p1, p2);
            double max = Math.Max(p1, p2);
            gap = newPerp < min ? min - newPerp : newPerp > max ? newPerp - max : 0;
        }
        else
        {
            continue;
        }

        if (gap > 0 && !IsWithinWallAxisLimit(gap, limitMm))
        {
            return (wall, gap);
        }
    }

    return null;
}
```

- [ ] **Step 4: Запустить тесты и убедиться в успешном прохождении**

Run: `dotnet test ../AutoDimensionModule.Tests`
Expected: PASS (все тесты, включая новые, проходят).

- [ ] **Step 5: Commit**

```bash
git add AutoDimensionModule/Services/PlanWallAxes.cs AutoDimensionModule.Tests/PlanWallAxesTests.cs
git commit -m "feat(autodim): check distance to perpendicular own walls in FindOwnWallBeyondLimit"
```

---

### Task 2: Обновление описания настройки в `DimensionSettingsCatalog` и документации

**Files:**

- Modify: `AutoDimensionModule/Core/DimensionSettingsCatalog.cs:243`
- Modify: `Docs/AutoDimension-Merging.md`

- [ ] **Step 1: Обновить описание настройки `OwnWallMaxMm` в `DimensionSettingsCatalog.cs`**

Уточнить текст: «Свои стены — стены, чей Id записан на линии. Для параллельных стен — расстояние до оси стены; для перпендикулярных — расстояние от ближайшего торца оси стены (пересекающие стену размеры дают зазор 0). Ось дальше порога от хоть одной своей стены — пару не берём.»

- [ ] **Step 2: Запустить тесты каталога настроек**

Run: `dotnet test ../AutoDimensionModule.Tests --filter "FullyQualifiedName~CatalogCoversEveryThresholdPropertyOnce"`
Expected: PASS.

- [ ] **Step 3: Commit**

```bash
git add AutoDimensionModule/Core/DimensionSettingsCatalog.cs Docs/AutoDimension-Merging.md
git commit -m "docs(autodim): update OwnWallMaxMm description for perpendicular walls"
```

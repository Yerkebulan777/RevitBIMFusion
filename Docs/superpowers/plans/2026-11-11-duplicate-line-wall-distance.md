# Проверка расстояния до стен передаваемых граней на этапе 10: Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Запретить удаление дубликата на этапе 10 (`DuplicateLineFilter`), если хотя бы одна из недублирующихся граней (стен), передаваемых победителю, отстоит от оси победителя дальше порога `DimensionThresholds.OwnWallMaxMm` (1500 мм).

**Architecture:** В `DimensionReferenceSelection.Face` и `DuplicateLineFilter.Candidate` сохраняются вычисленные 3D-центры граней `FaceCenters`. В `DuplicateLineFilter` метод `CanAdoptTransferredFaces` проверяет поперечное расстояние от оси победителя до каждой передаваемой недублирующейся грани: если передаваемых граней нет или все они $\le 1500$ мм от оси победителя, удаление разрешается; если $> 1500$ мм — блокируется, сохраняя линию для более близких дубликатов.

**Tech Stack:** C# 14 / .NET 8 (xUnit тесты), .NET 48 / net8.0-windows (Revit API).

**Spec:** `Docs/superpowers/specs/2026-11-11-duplicate-line-wall-distance-design.md`

## Global Constraints

- Порог расстояния: `DimensionThresholds.OwnWallMaxMm` (1500.0 мм).
- Не менять критерии парности кандидатов `IsCandidatePair` и геометрической схожести `HasSimilarGeometry`.
- Все 2496 существующих тестов `AutoDimensionModule.Tests` должны проходить без регрессий.
- Стиль кода: clear → simple → efficient (STYLEGUIDE.md).

## Review Focus

1. **Идентичные наборы граней (`HaveSameFaces == true`):** не передают уникальных граней (`taken.Length == 0`), удаление не должно блокироваться.
2. **Синтетические тесты без геометрии (`FaceCenters` пустой):** fallback на проекцию оси линии проигравшего (`loser.Line.ProjectInto(winner.Line)`).
3. **Встречные нормали линий:** скалярное произведение `center.DotProduct(winner.Line.ShiftNormal)` корректно проецирует положение грани в базис победителя независимо от направления нормали проигравшего.
4. **Грани стен вдоль линии (`AlongFaces`):** исключаются из передачи победителю и не должны учитываться при проверке расстояния.
5. **Граничная дистанция ровно 1500 мм:** должна разрешать удаление (допуск `1e-9`).

---

### Task 1: Сохранение 3D-центров граней в `DimensionReferenceSelection` и `Candidate`

**Files:**

- Modify: `AutoDimensionModule/Services/DimensionReferenceSelection.cs:11-17, 95-108`
- Modify: `AutoDimensionModule/Core/DuplicateLineSelection.cs:106-118`
- Modify: `AutoDimensionModule/Core/DuplicateLineFilter.cs:9-27`
- Test: `AutoDimensionModule.Tests/DuplicateLineFilterTests.cs`

**Interfaces:**

- Produces: `DimensionReferenceSelection.Face.Center: XYZ`
- Produces: `DuplicateLineFilter.Candidate.FaceCenters: XYZ[]`

- [ ] **Step 1: Написать тест на сохранение центров граней в `Candidate`**

Добавить в `DuplicateLineFilterTests.cs` тест, проверяющий, что при наличии `FaceCenters` в `Candidate` они сохраняются и доступны.

```csharp
[Fact]
public void CandidateRetainsFaceCenters()
{
    XYZ[] centers = [new XYZ(10, 20, 0), new XYZ(10, 25, 0)];
    var candidate = Line(1, 1, "a", "b") with { FaceCenters = centers };
    Assert.Equal(centers, candidate.FaceCenters);
}
```

- [ ] **Step 2: Запустить тест и убедиться в ошибке компиляции (свойство еще не объявлено)**

Run: `dotnet test ../AutoDimensionModule.Tests --filter "FullyQualifiedName~CandidateRetainsFaceCenters"`
Expected: FAIL (CS1061: 'Candidate' does not contain a definition for 'FaceCenters')

- [ ] **Step 3: Добавить `Center` в `DimensionReferenceSelection.Face` и `FaceCenters` в `DuplicateLineFilter.Candidate`**

1. В `AutoDimensionModule/Services/DimensionReferenceSelection.cs` в `record struct Face`:

```csharp
internal XYZ Center { get; init; } = XYZ.Zero;
```

2. В `AutoDimensionModule/Core/DuplicateLineFilter.cs` в `record struct Candidate`:

```csharp
internal XYZ[] FaceCenters { get; init; } = [];
```

3. В `AutoDimensionModule/Core/DuplicateLineSelection.cs` при заполнении `faces[index]` передавать вычисленный `Center = center`.
4. В `AutoDimensionModule/Services/DimensionReferenceSelection.cs` в методе `EvaluateLineCandidates` заполнять `FaceCenters`:

```csharp
FaceCenters = [.. picked.Select(static face => face.Center)],
```

- [ ] **Step 4: Запустить тесты и проверить успешное прохождение**

Run: `dotnet test ../AutoDimensionModule.Tests --filter "FullyQualifiedName~CandidateRetainsFaceCenters"`
Expected: PASS

- [ ] **Step 5: Запустить всю тестовую сборку**

Run: `dotnet test ../AutoDimensionModule.Tests`
Expected: PASS (все тесты проходят)

---

### Task 2: Реализация проверки расстояния передаваемых граней `CanAdoptTransferredFaces` в `DuplicateLineFilter`

**Files:**

- Modify: `AutoDimensionModule/Core/DuplicateLineFilter.cs:70-85, 218-230`
- Test: `AutoDimensionModule.Tests/DuplicateLineGeometryTests.cs`

**Interfaces:**

- Consumes: `DuplicateLineFilter.Candidate.FaceCenters`, `DimensionThresholds.OwnWallMaxMm`
- Produces: `DuplicateLineFilter.CanAdoptTransferredFaces(Candidate winner, Candidate loser): bool`

- [ ] **Step 1: Написать падающие тесты на поведение `CanAdoptTransferredFaces` и `SelectSurvivingLines`**

Добавить в `DuplicateLineGeometryTests.cs`:

1. `SimilarLineWithTransferredFaceBeyond1500MmIsNotRemoved`: победитель на perp 0, проигравший на perp 2900, у проигравшего есть уникальная грань с центром на perp 2900. Проигравший НЕ должен удаляться (`removal is null`).
2. `SimilarLineWithTransferredFaceWithin1500MmIsRemoved`: победитель на perp 0, проигравший на perp 1100, уникальная грань на perp 1100. Проигравший удаляется (`removal is not null`).
3. `SameFacesCandidateBeyond1500MmIsRemoved`: победитель и проигравший имеют полностью одинаковые грани (нет передаваемых). Проигравший удаляется, так как передаваемых граней нет.

```csharp
[Fact]
public void SimilarLineWithTransferredFaceBeyondLimitIsNotRemoved()
{
    // Победитель: perp = 0, грани "common", "win_only"
    var first = Line(1, 2, 2000, 0, [0, 500]) with
    {
        Faces = ["common", "win_only"],
        FaceAlongMm = [0, 500],
        FaceCenters = [new XYZ(0, 0, 0), new XYZ(500, 0, 0)]
    };
    // Проигравший: perp = 2900 мм (смещение по Y в базисе X), грани "common", "loser_unique"
    double offsetFt = UnitManager.MmToFoot(2900);
    var second = Line(2, 1, 2000, 2900, [0, 600]) with
    {
        Faces = ["common", "loser_unique"],
        FaceAlongMm = [0, 600],
        FaceCenters = [new XYZ(0, offsetFt, 0), new XYZ(600, offsetFt, 0)]
    };
    var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
    Assert.Null(result[1].Removal);
}

[Fact]
public void SimilarLineWithTransferredFaceWithinLimitIsRemoved()
{
    var first = Line(1, 2, 2000, 0, [0, 500]) with
    {
        Faces = ["common", "win_only"],
        FaceAlongMm = [0, 500],
        FaceCenters = [new XYZ(0, 0, 0), new XYZ(500, 0, 0)]
    };
    double offsetFt = UnitManager.MmToFoot(1100);
    var second = Line(2, 1, 2000, 1100, [0, 600]) with
    {
        Faces = ["common", "loser_unique"],
        FaceAlongMm = [0, 600],
        FaceCenters = [new XYZ(0, offsetFt, 0), new XYZ(600, offsetFt, 0)]
    };
    var result = DuplicateLineFilter.SelectSurvivingLines([first, second]);
    Assert.NotNull(result[1].Removal);
}
```

- [ ] **Step 2: Запустить тесты и убедиться, что тест `SimilarLineWithTransferredFaceBeyondLimitIsNotRemoved` падает**

Run: `dotnet test ../AutoDimensionModule.Tests --filter "FullyQualifiedName~SimilarLineWithTransferredFace"`
Expected: FAIL (проигравший удаляется, так как проверка расстояния еще не внедрена)

- [ ] **Step 3: Реализовать метод `CanAdoptTransferredFaces` и проверку в `SelectSurvivingLines`**

В `AutoDimensionModule/Core/DuplicateLineFilter.cs`:

1. Реализовать `CanAdoptTransferredFaces`:

```csharp
internal static bool CanAdoptTransferredFaces(Candidate winner, Candidate loser)
{
    HashSet<int> matched = [.. MatchProjectedFaces(winner, loser).Select(static pair => pair.Second)];
    int[] taken = [.. Enumerable.Range(0, loser.Faces.Length)
        .Where(i => !matched.Contains(i) && !loser.AlongFaces.Contains(loser.Faces[i]))];

    if (taken.Length == 0)
    {
        return true;
    }

    double maxDistanceFt = UnitManager.MmToFoot(DimensionThresholds.OwnWallMaxMm);
    foreach (int index in taken)
    {
        double distanceFt = MeasureFacePerpDistance(winner.Line, loser, index);
        if (distanceFt > maxDistanceFt + 1e-9)
        {
            return false;
        }
    }

    return true;
}

private static double MeasureFacePerpDistance(DimLine winnerLine, Candidate loser, int faceIndex)
{
    if (loser.FaceCenters.Length > faceIndex && !loser.FaceCenters[faceIndex].IsZeroLength())
    {
        double facePerp = loser.FaceCenters[faceIndex].DotProduct(winnerLine.ShiftNormal);
        return Math.Abs(facePerp - winnerLine.PerpOffset);
    }

    (_, _, double loserPerp) = loser.Line.ProjectInto(winnerLine);
    return Math.Abs(winnerLine.PerpOffset - loserPerp);
}
```

2. В цикле `SelectSurvivingLines` дополнить условие:

```csharp
else if (priority < 0 && (same || AreSimilarCandidates(candidates[winner], candidates[partner]))
    && CanAdoptTransferredFaces(candidates[winner], candidates[partner]))
{
    removals[partner] = new Removal(same, [winner]) { Similar = !same };
    heldFaces[winner] = AdoptFaces(heldFaces[winner], heldFaces[partner]);
}
```

- [ ] **Step 4: Запустить тесты и убедиться, что они проходят**

Run: `dotnet test ../AutoDimensionModule.Tests --filter "FullyQualifiedName~SimilarLineWithTransferredFace"`
Expected: PASS

- [ ] **Step 5: Запустить полный набор тестов проекта**

Run: `dotnet test ../AutoDimensionModule.Tests`
Expected: PASS (все 2496+ тестов проходят)

---

### Task 3: Документация и финальная верификация

**Files:**

- Modify: `Docs/AutoDimension-Rooms.md:255-263`

- [ ] **Step 1: Обновить документацию этапа 10 в `Docs/AutoDimension-Rooms.md`**

Добавить в пункт «Похожие линии» описание правила проверки расстояния для передаваемых граней:
_Победитель забирает несовпадающие грани проигравшего только при условии, что каждая передаваемая грань находится на расстоянии $\le 1500$ мм (`OwnWallMaxMm`) от оси победителя. Если хотя бы одна передаваемая грань находится дальше порога, снятие дубликата блокируется, и линия остаётся в наборе выживших._

- [ ] **Step 2: Запустить полный тестовый прогон решения**

Run: `dotnet test ../AutoDimensionModule.Tests`
Expected: PASS

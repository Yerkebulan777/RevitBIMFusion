# Plan Line Dimensions Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** После отрисовки debug-линий создать по одной линейной размерной цепочке на каждую сторону периметра (offset) и каждую финальную `RoomLine`, свидетели — уже собранные `DimensionElementIds`.

**Architecture:** Общего DTO/`record`/`class` «линия + Id» нет. Id читаются с самой линии (`ContourLine.DimensionElementIds` / `RoomLine.DimensionElementIds`). Чистая классификация оси стены (вдоль / поперёк) — `LineDimensionWitness`. Revit-обёртка `PlanLineDimensioner` собирает `Reference` и вызывает `DimensionHelper.CreateDimension`. Сбор Id (`PerimeterLineDimensionIds` / `RoomLineDimensionIds`) не меняется.

**Tech Stack:** C#; Revit API; GeometryUtils; xunit net8; сборка `Debug.R23`.

## Global Constraints

- Нет унифицированного `DimensionChain` / общего типа линии. Два вызова одной функции `TryCreate(view, line, ids, type, logger)`.
- `GetRawElementId` не менять (GitNexus: CRITICAL, 8 прямых вызовов). Только добавить `CreateElementId`.
- `DimensionHelper` не менять — только вызывать существующие методы.
- Висящие оси периметра (`HangLines`) не образмеривать.
- Одна линия → одна цепочка со всеми найденными Id. Нужно ≥ 2 ссылок, иначе пропуск.
- Тип размера `RevitBIMFusion DIM` (дубликат первого линейного типа документа). Перед созданием удалять размеры этого типа на активном виде.
- Та же TX, что debug-линии (`doc.IsModifiable` уже true — `DimensionHelper` не откроет вложенную TX).
- Комментарии на русском; `STYLEGUIDE.md`; PolySharp на всех TFM.
- Тесты — только net8, без Revit API: линковать чистые `.cs` через `<Compile Include>`.
- Коммит только по запросу пользователя. Не делать `git commit`.
- Не менять `PerimeterLineDimensionIds` / `RoomLineDimensionIds` / модели `RoomLine` / `ContourLine`.
- Рабочая проверка: `dotnet test AutoDimensionModule.Tests` и `dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c Debug.R23`.

## File map

| File | Role |
|------|------|
| `AutoDimensionModule/Services/LineDimensionWitness.cs` | Чистая классификация оси относительно линии: Along / Crossing / Skew, sin 0.5° |
| `AutoDimensionModule.Tests/LineDimensionWitnessTests.cs` | Тесты классификации |
| `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj` | Линк `LineDimensionWitness.cs` + уже линкованный `RoomLineAngleTolerance.cs` |
| `AutoDimensionModule/Services/TopologyXyz.cs` | Добавить `CreateElementId(long)` — обратная к `GetRawElementId` |
| `AutoDimensionModule/Services/PlanLineDimensioner.cs` | EnsureType, RemovePrevious, TryCreate (Revit) |
| `AutoDimensionModule/Core/PlanDimensionCoordinator.cs` | После отрисовки: cleanup + два цикла Create |
| `AutoDimensionModule/Services/DimLog` / coordinator log | Сводка `dimensions: created {Created}, skip {Skip}` |
| `Docs/AutoDimension-Rooms.md` | `NewDimension` больше не «следующий шаг» |
| `Docs/AutoDimension-Perimeter.md` | Размер по offset-сторонам, hang без размера |
| `Docs/AutoDimension.md` | Результат включает размеры |
| `AutoDimensionModule/AGENTS.md` | Строка `PlanLineDimensioner` + лог `dimensions:` |
| `AutoDimensionModule.Tests/DocsLogConsistencyTests.cs` | Префикс `dimensions:` |

---

### Task 1: Classify wall axis vs dimension line

**Files:**

- Create: `AutoDimensionModule/Services/LineDimensionWitness.cs`
- Create: `AutoDimensionModule.Tests/LineDimensionWitnessTests.cs`
- Modify: `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`

**Interfaces:**

- Consumes: `RoomLineAngleTolerance.MergePairParallelSin`, `GeometryUtils.TopologyPoint`, `GeometryUtils.SegmentMergePredicate.AreParallel`
- Produces: `LineDimensionWitnessKind { Along, Crossing, Skew }` и `LineDimensionWitness.Classify(TopologyPoint lineDirection, TopologyPoint wallDirection)`

- [ ] **Step 1: Write the failing tests**

Создать `AutoDimensionModule.Tests/LineDimensionWitnessTests.cs`:

```csharp
using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class LineDimensionWitnessTests
{
    private static readonly TopologyPoint AlongX = new(1, 0);

    [Theory]
    [InlineData(0.0, LineDimensionWitnessKind.Along)]
    [InlineData(0.49, LineDimensionWitnessKind.Along)]
    [InlineData(90.0, LineDimensionWitnessKind.Crossing)]
    [InlineData(89.51, LineDimensionWitnessKind.Crossing)]
    [InlineData(45.0, LineDimensionWitnessKind.Skew)]
    [InlineData(3.0, LineDimensionWitnessKind.Skew)]
    public void ClassifyByAngleFromLineAxis(double angleDeg, LineDimensionWitnessKind expected)
    {
        double radians = angleDeg * Math.PI / 180.0;
        var wall = new TopologyPoint(Math.Cos(radians), Math.Sin(radians));
        Assert.Equal(expected, LineDimensionWitness.Classify(AlongX, wall));
    }

    [Fact]
    public void OppositeDirectionIsAlong()
    {
        Assert.Equal(LineDimensionWitnessKind.Along, LineDimensionWitness.Classify(AlongX, new TopologyPoint(-1, 0)));
    }

    [Fact]
    public void ZeroWallDirectionIsSkew()
    {
        Assert.Equal(LineDimensionWitnessKind.Skew, LineDimensionWitness.Classify(AlongX, new TopologyPoint(0, 0)));
    }

    [Fact]
    public void ZeroLineDirectionIsSkew()
    {
        Assert.Equal(LineDimensionWitnessKind.Skew, LineDimensionWitness.Classify(new TopologyPoint(0, 0), AlongX));
    }
}
```

В `AutoDimensionModule.Tests.csproj` в существующий `<ItemGroup>` с `Compile Include` добавить:

```xml
<Compile Include="..\AutoDimensionModule\Services\LineDimensionWitness.cs" Link="Services\LineDimensionWitness.cs" />
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test AutoDimensionModule.Tests --filter LineDimensionWitnessTests -v n`

Expected: FAIL — тип `LineDimensionWitness` не найден.

- [ ] **Step 3: Write minimal implementation**

Создать `AutoDimensionModule/Services/LineDimensionWitness.cs` (без Revit API):

```csharp
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal enum LineDimensionWitnessKind
{
    Along,
    Crossing,
    Skew,
}

// Ось элемента относительно размерной линии: тот же sin 0.5°, что у сбора Id.
internal static class LineDimensionWitness
{
    internal static LineDimensionWitnessKind Classify(TopologyPoint lineDirection, TopologyPoint wallDirection)
    {
        if (lineDirection.IsZeroLength() || wallDirection.IsZeroLength())
        {
            return LineDimensionWitnessKind.Skew;
        }

        TopologyPoint line = lineDirection.Normalize();
        TopologyPoint wall = wallDirection.Normalize();

        if (SegmentMergePredicate.AreParallel(line, wall, RoomLineAngleTolerance.MergePairParallelSin))
        {
            return LineDimensionWitnessKind.Along;
        }

        if (Math.Abs(line.Dot(wall)) < RoomLineAngleTolerance.MergePairParallelSin)
        {
            return LineDimensionWitnessKind.Crossing;
        }

        return LineDimensionWitnessKind.Skew;
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test AutoDimensionModule.Tests --filter LineDimensionWitnessTests -v n`

Expected: PASS, 4 теста (theory разворачивается в несколько).

- [ ] **Step 5: Do not commit**

Коммит запрещён Global Constraints.

---

### Task 2: Revit wrapper — type, cleanup, TryCreate

**Files:**

- Modify: `AutoDimensionModule/Services/TopologyXyz.cs`
- Create: `AutoDimensionModule/Services/PlanLineDimensioner.cs`

**Interfaces:**

- Consumes: `LineDimensionWitness.Classify`, `TopologyXyz.ToTopologyPoint` / `CreateElementId`, `DimensionHelper.GetWallCutEdgeReferences` / `GetWallFaceReferences` / `GetColumnFaceReferences` / `CreateDimension` / `GetDefaultLinearDimensionType`, `BoundaryWeightResolver.IsCurtain`
- Produces:
  - `TopologyXyz.CreateElementId(long raw) → ElementId`
  - `PlanLineDimensioner.DimensionTypeName = "RevitBIMFusion DIM"`
  - `PlanLineDimensioner.EnsureType(Document, ILogger?) → DimensionType?`
  - `PlanLineDimensioner.RemovePrevious(Document, View, DimensionType, ILogger?)`
  - `PlanLineDimensioner.TryCreate(View, Line, IReadOnlyList<long>, DimensionType, ILogger?) → bool`

- [ ] **Step 1: Add `CreateElementId` next to `GetRawElementId`**

В `TopologyXyz.cs` сразу после `GetRawElementId` (тело `GetRawElementId` не менять):

```csharp
    public static ElementId CreateElementId(long raw) =>
#if NET5_0_OR_GREATER || REVIT2024
        new ElementId(raw);
#else
        new ElementId((int)raw);
#endif
```

- [ ] **Step 2: Implement `PlanLineDimensioner`**

Создать `AutoDimensionModule/Services/PlanLineDimensioner.cs`:

```csharp
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Размерная цепочка по уже собранным DimensionElementIds. Общего DTO линии нет.
internal static class PlanLineDimensioner
{
    internal const string DimensionTypeName = "RevitBIMFusion DIM";

    internal static DimensionType? EnsureType(Document doc, ILogger? logger)
    {
        DimensionType? existing = DimensionHelper.GetLinearDimensionTypes(doc)
            .FirstOrDefault(type => type.Name == DimensionTypeName);
        if (existing is not null)
        {
            return existing;
        }

        DimensionType? source = DimensionHelper.GetDefaultLinearDimensionType(doc);
        if (source is null)
        {
            logger?.LogWarning("dimensions: no linear DimensionType in document");
            return null;
        }

        return source.Duplicate(DimensionTypeName) as DimensionType;
    }

    internal static void RemovePrevious(Document doc, View view, DimensionType dimensionType, ILogger? logger)
    {
        var ids = new List<ElementId>();
        foreach (Element element in new FilteredElementCollector(doc, view.Id)
                     .OfClass(typeof(Dimension))
                     .WhereElementIsNotElementType())
        {
            if (element.GetTypeId() == dimensionType.Id)
            {
                ids.Add(element.Id);
            }
        }

        if (ids.Count == 0)
        {
            return;
        }

        _ = doc.Delete(ids);
        logger?.LogDebug("dimensions: removed previous {Count}", ids.Count);
    }

    internal static bool TryCreate(
        View view,
        Line line,
        IReadOnlyList<long> elementIds,
        DimensionType dimensionType,
        ILogger? logger)
    {
        if (line is null || !line.IsBound || elementIds is null || elementIds.Count == 0)
        {
            return false;
        }

        var references = new List<Reference>();
        using Options options = new() { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
        XYZ lineDirection = line.Direction;

        foreach (long rawId in elementIds)
        {
            if (rawId == 0)
            {
                continue;
            }

            Element? element = view.Document.GetElement(TopologyXyz.CreateElementId(rawId));
            if (element is null)
            {
                continue;
            }

            AppendWitnesses(element, view, lineDirection, options, references);
        }

        if (references.Count < 2)
        {
            return false;
        }

        return DimensionHelper.CreateDimension(view, line, references, dimensionType, offset: null, logger) is not null;
    }

    private static void AppendWitnesses(
        Element element,
        View view,
        XYZ lineDirection,
        Options options,
        List<Reference> references)
    {
        if (element is Wall wall)
        {
            if (BoundaryWeightResolver.IsCurtain(wall))
            {
                return;
            }

            AppendWall(wall, view, lineDirection, options, references);
            return;
        }

        if (element is FamilyInstance instance
            && instance.Category is not null
            && instance.Category.Id == new ElementId(BuiltInCategory.OST_StructuralColumns))
        {
            AppendAll(DimensionHelper.GetColumnFaceReferences(instance, lineDirection, options), references);
        }
    }

    private static void AppendWall(
        Wall wall,
        View view,
        XYZ lineDirection,
        Options options,
        List<Reference> references)
    {
        if (wall.Location is not LocationCurve { Curve: Line locationLine })
        {
            AppendAll(DimensionHelper.GetWallFaceReferences(wall, lineDirection, options), references);
            return;
        }

        LineDimensionWitnessKind kind = LineDimensionWitness.Classify(
            TopologyXyz.ToTopologyPoint(lineDirection),
            TopologyXyz.ToTopologyPoint(locationLine.Direction));

        switch (kind)
        {
            case LineDimensionWitnessKind.Along:
                AppendAll(DimensionHelper.GetWallCutEdgeReferences(wall, view, lineDirection), references);
                break;
            case LineDimensionWitnessKind.Crossing:
                AppendAll(DimensionHelper.GetWallFaceReferences(wall, lineDirection, options), references);
                break;
        }
    }

    private static void AppendAll(ReferenceArray source, List<Reference> target)
    {
        foreach (Reference reference in source)
        {
            if (reference is not null)
            {
                target.Add(reference);
            }
        }
    }
}
```

`ReferenceArray` в Revit реализует `IEnumerable` — `foreach` допустим. Если компилятор на net47 ругнётся — заменить на цикл `for (int i = 0; i < source.Size; i++) target.Add(source.get_Item(i));`.

Разделитель помещений и прочие категории пропускаются (нет ссылки) — YAGNI.

- [ ] **Step 3: Build module**

Run: `dotnet build AutoDimensionModule/AutoDimensionModule.csproj -c Debug.R23`

Expected: 0 errors.

- [ ] **Step 4: Do not commit**

---

### Task 3: Wire into coordinator + docs

**Files:**

- Modify: `AutoDimensionModule/Core/PlanDimensionCoordinator.cs`
- Modify: `AutoDimensionModule.Tests/DocsLogConsistencyTests.cs`
- Modify: `Docs/AutoDimension-Rooms.md`
- Modify: `Docs/AutoDimension-Perimeter.md`
- Modify: `Docs/AutoDimension.md`
- Modify: `AutoDimensionModule/AGENTS.md`

**Interfaces:**

- Consumes: `PlanLineDimensioner.EnsureType` / `RemovePrevious` / `TryCreate`
- Produces: в той же TX после debug-линий — размеры; лог `dimensions: created {Created}, skip {Skip}`

Перед правкой `Execute` / `DrawPerimeterLines`: GitNexus impact `Execute` — LOW (1 caller: `AutoDimensiondHandler`). Не менять сигнатуру `Execute`.

- [ ] **Step 1: Keep offset contour lines in the draw TX**

`DrawPerimeterLines` сейчас выбрасывает `offset.Lines` после отрисовки. Вернуть их вместе со счётчиком.

Заменить `DrawPerimeterLines` так, чтобы возвращал `(int Drawn, IReadOnlyList<PerimeterContour.ContourLine> OffsetLines)`:

```csharp
    private static (int Drawn, IReadOnlyList<PerimeterContour.ContourLine> OffsetLines) DrawPerimeterLines(
        View view, PerimeterFindResult perimeter, ElementId lineStyleId)
    {
        PerimeterContour.BuildResult result = PerimeterContour.Build(
            perimeter.RawWallSegments,
            perimeter.ColumnAxisSegments,
            view);

        PerimeterContourOffset.Result offset = PerimeterContourOffset.Apply(result.ContourLines, perimeter.FloodGrid);
        int drawnValid = DrawLines(view, offset.Lines, DebugWorksets.PerimeterColor, "perimeter contour", lineStyleId);
        int drawnHang = DrawLines(view, result.HangLines, DebugWorksets.PerimeterHangColor, "perimeter contour: hanging", lineStyleId);

        return (drawnValid + drawnHang, offset.Lines);
    }
```

В колбэке TX `Execute` после `Ensure` стилей и **до** отрисовки (чтобы старые размеры не мешали виду), либо сразу после `RemovePreviousDebugLines`:

```csharp
                DimensionType? dimensionType = PlanLineDimensioner.EnsureType(doc, log.Logger);
                if (dimensionType is not null)
                {
                    PlanLineDimensioner.RemovePrevious(doc, view, dimensionType, log.Logger);
                }

                (int perimeterCount, IReadOnlyList<PerimeterContour.ContourLine> perimeterLines) =
                    DrawPerimeterLines(view, perimeterFindResult, styles.Perimeter);
                perimeterDrawn = perimeterCount;
                roomDrawn = DrawRoomLines(view, stages, styles, log);

                int created = 0;
                int skip = 0;
                if (dimensionType is not null)
                {
                    foreach (PerimeterContour.ContourLine contourLine in perimeterLines)
                    {
                        if (PlanLineDimensioner.TryCreate(
                                view, contourLine.Geometry, contourLine.DimensionElementIds, dimensionType, log.Logger))
                        {
                            created++;
                        }
                        else
                        {
                            skip++;
                        }
                    }

                    foreach (RoomLine roomLine in stages.Culled)
                    {
                        if (!TryBuildDimensionLine(view, roomLine, out Line dimLine)
                            || !PlanLineDimensioner.TryCreate(
                                view, dimLine, roomLine.DimensionElementIds, dimensionType, log.Logger))
                        {
                            skip++;
                            continue;
                        }

                        created++;
                    }
                }

                log.Logger?.LogInformation("dimensions: created {Created}, skip {Skip}", created, skip);
```

`perimeterDrawn` объявлен снаружи колбэка — присвоить как сейчас. Имя TX можно оставить `"Auto Dimension debug lines"` (в TX теперь и размеры; не переименовывать без нужды).

Hang-линии в цикл `TryCreate` не попадают.

- [ ] **Step 2: DocsLogConsistencyTests prefix**

В массив `LogPrefixes` добавить `"dimensions:"` (рядом с `"room-stages:"`).

- [ ] **Step 3: Docs**

`Docs/AutoDimension-Rooms.md` — заменить фразу «`NewDimension` — следующий шаг.» на:

«После cull TX отрисовки вызывает `PlanLineDimensioner.TryCreate` по `RoomLine.DimensionElementIds`: стена вдоль → торцы (`GetWallCutEdgeReferences`), стена поперёк → грани с нормалью вдоль линии (`GetWallFaceReferences`), колонна → грани. < 2 ссылок → пропуск. Лог: `dimensions: created {Created}, skip {Skip}`.»

`Docs/AutoDimension-Perimeter.md` шаг 8 — заменить «`DimensionElementIds` на debug-линии не влияют — для последующего размера.» на:

«После отрисовки offset-сторон (не hang) — одна размерная цепочка на сторону по `ContourLine.DimensionElementIds` (`PlanLineDimensioner.TryCreate`). Висящие оси не образмериваются.»

`Docs/AutoDimension.md` — в абзац «Результат — отладочные `DetailLine`…» добавить: «и линейные размеры типа `RevitBIMFusion DIM` по `DimensionElementIds`.»

`AutoDimensionModule/AGENTS.md`:

- В таблицу Structure — строка `Services/PlanLineDimensioner.cs`: Revit-обёртка размера: тип `RevitBIMFusion DIM`, снятие прошлого запуска на виде, `TryCreate(view, Line, DimensionElementIds)`. Стена вдоль → торцы, поперёк → грани. Без общего DTO линии.
- В Entry / Summaries — добавить `dimensions` (`created` / `skip`).

- [ ] **Step 4: Verify**

Run:

```
dotnet test AutoDimensionModule.Tests
dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c Debug.R23
```

Expected: все тесты зелёные; сборка без ошибок. Если Revit открыт — DLL в AddIns обновится, для проверки нужен перезапуск Revit.

- [ ] **Step 5: Do not commit**

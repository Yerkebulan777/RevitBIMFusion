# Wall Contour Gap Fallback Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Построить один красный замкнутый контур только по найденным периметральным стенам, сохраняя глубокие ниши, соединяя разрывы до 1500 мм и применяя nearest-end fallback только при отсутствии продолжения.

**Architecture:** `PerimeterElementFinder` один раз сохраняет наружную сторону, точки и нормализованное направление каждого выбранного стенового footprint. Чистый `GeometryUtils.WallContourBuilder` упорядочивает готовые участки, добавляет соединения по приоритету natural → 1500 мм → fallback и не обращается к Revit API; Revit-адаптер только проверяет параллельность и создаёт линии.

**Tech Stack:** C#, Revit API, `GeometryUtils` (`netstandard2.0`), `AutoDimensionModule`, Microsoft.Extensions.Logging.

## Global Constraints

- Flood-поиск и выделение стен, колонн, балок и линий разделения не менять.
- Красный контур строить только по найденным `Wall`.
- Не читать `Wall.Location`, не тесселировать и не выполнять flood-пробы повторно после `PerimeterElementFinder`.
- Использовать `ContourVertexMergeMm = 300` мм для natural-соединений и `ContourGapBridgeMm = 1500` мм для обычных разрывов.
- Fallback не ограничивать расстоянием, но запускать только при отсутствии natural/1500-кандидата.
- Не допускать самопересечения и частичной отрисовки.
- Не создавать и не запускать тесты.
- Сохранять совместимость `net47`, `net48`, `net8.0-windows` и Revit 2019–2026.

---

### Task 1: Revit-free контракты и построитель стеновой цепи

**Files:**
- Create: `GeometryUtils/WallContourModels.cs`
- Create: `GeometryUtils/WallContourBuilder.cs`
- Delete: `GeometryUtils/ConvexHullBuilder.cs`
- Modify: `GeometryUtils/AGENTS.md`

**Interfaces:**
- Consumes: `TopologyPoint`, `PlanarMath.SegmentsIntersect`.
- Produces:

```csharp
public sealed record WallContourSourceSegment(long SourceId, TopologyPoint Start, TopologyPoint End, TopologyPoint WallDirection);

public enum WallContourEdgeKind
{
    Wall,
    NaturalConnector,
    GapConnector,
    FallbackConnector
}

public sealed record WallContourEdge(TopologyPoint Start, TopologyPoint End, WallContourEdgeKind Kind, long SourceId, TopologyPoint WallDirection);

public sealed record WallContourStats(int NaturalConnections, int GapConnections, int FallbackConnections, double MaxConnectorLength);

public sealed record WallContourBuildResult(IReadOnlyList<WallContourEdge> Edges, WallContourStats Stats, string? FailureReason);

public static class WallContourBuilder
{
    public static WallContourBuildResult Build(IReadOnlyList<WallContourSourceSegment> segments, double naturalGap, double maxBridgeGap, double geometryTolerance);
}
```

- [x] **Step 1: Выполнить GitNexus impact для `TopologyPoint`, `PlanarMath.SegmentsIntersect` и удаляемого `ConvexHullBuilder`**

Expected: shared geometry impact не выше MEDIUM; при HIGH/CRITICAL предупредить пользователя до изменения символов.

- [x] **Step 2: Добавить модели с provenance**

Создать контракты выше. Для `Wall` сохранять `SourceId` и уже нормализованный `WallDirection`; для connector использовать `SourceId = 0` и нулевой `WallDirection`.

- [x] **Step 3: Реализовать детерминированное построение цепи**

Алгоритм `Build`:

1. отклонить пустой список и сегменты нулевой длины;
2. стабильно отсортировать стартовые варианты по минимальным `X`, `Y`, `SourceId`, попробовать обе ориентации;
3. на каждом шаге рассмотреть оба направления каждого неиспользованного исходного сегмента;
4. присвоить кандидату приоритет `NaturalConnector`, если gap ≤ `naturalGap`, `GapConnector`, если gap ≤ `maxBridgeGap`, иначе `FallbackConnector`;
5. сортировать по виду соединения, расстоянию, величине поворота и `SourceId`;
6. выбрать первый вариант, чьи connector и стеновой участок не пересекают уже построенные несоседние стороны;
7. добавить connector только при gap > `geometryTolerance`, затем добавить стеновой участок без изменения его направления;
8. после использования всех исходных сегментов замкнуть конец на начало по тем же порогам;
9. вернуть failure, если замыкание без самопересечения невозможно.

`NaturalConnector` всегда рассматривается раньше `GapConnector`, а оба — раньше `FallbackConnector`. Ограничение длины у fallback отсутствует.

- [x] **Step 4: Удалить выпуклую оболочку и обновить `GeometryUtils/AGENTS.md`**

Удалить `ConvexHullBuilder.cs`; заменить описание convex hull описанием `WallContourBuilder`, моделей provenance, порогового и fallback-соединения.

- [x] **Step 5: Собрать `GeometryUtils`**

Run: `dotnet build GeometryUtils/GeometryUtils.csproj`

Expected: `Build succeeded`, 0 ошибок.

### Task 2: Однократно подготовить наружные стеновые участки

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterElementFinder.cs`
- Modify: `AutoDimensionModule/Services/PerimeterFindResult.cs`

**Interfaces:**
- Consumes: существующие `Footprint`, суммарные `FacadeEvidence.Plus/Minus`, итоговые `Elements`.
- Produces:

```csharp
public sealed record PerimeterFindResult(
    List<Element> Elements,
    IReadOnlyList<WallContourSourceSegment> WallContourSegments);
```

`FloodClassificationResult` дополнительно хранит `Dictionary<ElementId, int> WallOutsideSides`, где `1` означает `Plus`, `-1` — `Minus`.

- [x] **Step 1: Выполнить GitNexus impact для `PerimeterFindResult`, `FindPerimeterElements`, `CollectFloodCandidates` и `FloodClassificationResult`**

Expected: основной DIM execution flow; HIGH/CRITICAL сообщить пользователю до редактирования.

- [x] **Step 2: Сохранить наружную сторону во время существующих flood-измерений**

При обработке `FacadeEvidence` для выбранного `Wall` записать один знак:

```csharp
wallOutsideSides[elementId] = evidence.Plus >= evidence.Minus ? 1 : -1;
```

Не вызывать `MeasureOutsideLength` второй раз.

- [x] **Step 3: Один раз сформировать готовые стеновые участки**

После окончательного `perimeter` создать `perimeterIds` и пройти уже собранные footprint. Пропускать всё, что не `Wall`, не входит в `perimeterIds` или не имеет сохранённой наружной стороны. Один раз вычислить `length`, `direction`, `normal`, наружный offset и создать `WallContourSourceSegment`.

```csharp
double directionX = dx / length;
double directionY = dy / length;
double offsetX = -directionY * footprint.HalfWidth * outsideSide;
double offsetY = directionX * footprint.HalfWidth * outsideSide;
```

- [x] **Step 4: Передать готовые сегменты через `PerimeterFindResult`**

Для пустого результата вернуть `new PerimeterFindResult([], [])`; convex-hull vertices/source-count удалить из DTO и потребителей.

### Task 3: Проверить параллельность и атомарно нарисовать контур

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs`
- Modify: `AutoDimensionModule/Services/PerimeterDimensionService.cs`

**Interfaces:**
- Consumes: `PerimeterFindResult.WallContourSegments`, `WallContourBuilder.Build`.
- Produces:

```csharp
internal sealed record BuildResult(
    List<Line> Lines,
    int WallCount,
    int SourceSegmentCount,
    WallContourStats Stats);
```

- [x] **Step 1: Выполнить GitNexus impact для `PerimeterContourBuilder.Build`, `BuildResult` и `LogDebugContourSummary`**

Expected: затронут только красный DIM-контур; HIGH/CRITICAL сообщить пользователю до редактирования.

- [x] **Step 2: Построить геометрическую цепь с существующими порогами**

Вызвать `WallContourBuilder.Build` с `ContourVertexMergeMm`, `ContourGapBridgeMm` и `1e-9`. При `FailureReason != null` записать warning и вернуть пустые линии со статистикой.

- [x] **Step 3: Проверить стеновые стороны без повторного чтения стены**

Для каждого `WallContourEdgeKind.Wall` сравнить сохранённый `WallDirection` с вектором готовой стороны:

```csharp
TopologyPoint delta = edge.End - edge.Start;
bool parallel = Math.Abs(edge.WallDirection.Cross(delta)) <= 1e-9 * Math.Max(1, delta.Length);
```

Не получать `Wall`, `LocationCurve` или тесселляцию. Любая ошибка параллельности отклоняет весь контур.

- [x] **Step 4: Сохранить Revit-валидацию и атомарность**

Для всех сторон проверить `XYZ.IsWithinLengthLimits` и `ShortCurveTolerance`, затем создать `Line`. Существующую единую `SubTransaction`, rollback и вес 10 не менять.

- [x] **Step 5: Обновить сводный лог**

Использовать сообщение:

```text
Шаг 1c debug: контур стен — стен={Walls}, исходныхУчастков={SourceSegments}, natural={Natural}, до1500={Gap}, fallback={Fallback}, maxСоединение={MaxConnector}, сторон={Sides}, нарисовано={Drawn}/{Total}
```

### Task 4: Документация и полная проверка

**Files:**
- Modify: `AutoDimensionModule/AGENTS.md`
- Modify: `Docs/AutoDimension.md`

- [x] **Step 1: Обновить документацию шага 1c**

Удалить описание выпуклой оболочки. Зафиксировать: контур только по выбранным стенам; точки/направления вычисляются один раз; приоритет wall continuation → 1500 мм → nearest fallback; стеновые стороны параллельны осям; остальные найденные типы только выделяются.

- [x] **Step 2: Отформатировать изменённые C# файлы**

Run: `dotnet restore RevitBIMFusion.sln`, затем `dotnet format RevitBIMFusion.sln --no-restore --include <changed-csharp-files>`.

Expected: exit code 0.

- [x] **Step 3: Собрать обязательные конфигурации без тестов**

Run:

```powershell
dotnet build -c "Debug.R19"
dotnet build -c "Debug.R23"
dotnet build -c "Debug.R26"
```

Expected: все три сборки завершаются успешно, 0 ошибок.

- [x] **Step 4: Выполнить GitNexus и diff-проверки**

Run GitNexus `detect_changes(scope: "all")`, затем `git diff --check` и `git status --short`.

Expected: изменены только `GeometryUtils`, DIM-контур и его документация; тестовых файлов нет.

## Self-Review

- Spec coverage: wall-only source, однократное вычисление, пороги 300/1500, fallback без лимита, приоритет продолжения, параллельность, самопересечения, атомарность, логи и документация покрыты Tasks 1–4.
- Placeholder scan: незаполненных действий и неопределённых контрактов нет.
- Type consistency: `WallContourSourceSegment` создаётся в Task 2, хранится в `PerimeterFindResult`, потребляется `WallContourBuilder` и проверяется Revit-адаптером в Task 3.

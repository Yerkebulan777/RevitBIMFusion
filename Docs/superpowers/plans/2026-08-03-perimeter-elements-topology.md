# Perimeter-Only Topology Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Строить topology и красный debug-контур только по окончательно найденным flood-элементам периметра, включая стены, колонны, балки и линии разделения помещений.

**Architecture:** `PerimeterElementFinder` один раз собирает footprint-точки всех поддержанных элементов. После flood эти же footprint фильтруются по окончательным идентификаторам и только затем передаются в существующий `TopologyBuilder`. `PerimeterContourBuilder` получает только итоговые элементы: стены преобразует в фасадные стороны, а не-стенные рёбра использует напрямую.

**Tech Stack:** C# latest, .NET Standard 2.0, net47/net48/net8.0-windows7.0, Autodesk Revit API 2019/2023/2026, GitNexus.

## Global Constraints

- Не создавать тестовые проекты, тестовые файлы и тестовые зависимости.
- Не изменять `RevitBIMFusion.sln` и `Directory.Packages.props` ради тестов.
- Не откатывать существующие изменения пользователя в корневых `AGENTS.md` и `CLAUDE.md`.
- Перед изменением любого метода или класса выполнить upstream impact-анализ; при HIGH/CRITICAL остановиться и предупредить пользователя.
- Геометрия Revit читается один раз: повторно собирать точки после flood запрещено.
- Topology не добавляет элементы в периметр и не влияет на flood-классификацию.
- Каждый `SourceId` topology принадлежит итоговым `PerimeterFindResult.Elements`.
- Один синтаксис C# должен собираться для `Debug.R19`, `Debug.R23`, `Debug.R26`.
- Перед коммитом выполнить `detect_changes`; перед завершением сравнить область изменений с `master`.

---

## File Map

- Modify: `AutoDimensionModule/Services/PerimeterElementFinder.cs` — flood-only состав периметра и topology по выбранным footprint всех типов.
- Modify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs` — смешанные стороны: фасад стены либо topology-ребро другого элемента.
- Modify: `AutoDimensionModule/Services/PerimeterDimensionService.cs` — убрать передачу полного `collected`.
- Modify: `AutoDimensionModule/Core/PlanDimensionCoordinator.cs` — вызвать упрощённый API отрисовки.
- Modify: `Docs/AutoDimension.md` — flood как единственный источник состава периметра.
- Modify: `AutoDimensionModule/AGENTS.md` — актуализировать роли сервисов.
- Modify: `Docs/superpowers/specs/2026-08-03-perimeter-elements-topology-design.md` — убрать тестовые требования.

---

### Task 1: Строить topology только из выбранных footprint

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterElementFinder.cs:20-81,143-282`

**Interfaces:**
- Consumes: существующий `TopologyBuilder.Build(IReadOnlyList<TopologyInputSegment>, TopologyBuildOptions, TopologyOutsideProbe)`.
- Produces: `PerimeterFindResult`, в котором topology построен только по `Elements`.

- [ ] **Step 1: Выполнить обязательный impact-анализ**

Run GitNexus upstream impact для:

```text
PerimeterElementFinder.FindPerimeterElements
PerimeterElementFinder.CollectFloodCandidates
PerimeterElementFinder.BuildTopologyInputs
PerimeterElementFinder.BuildTopology
```

Expected: зафиксированы прямые callers, процессы и risk; HIGH/CRITICAL сообщается пользователю до правок.

- [ ] **Step 2: Удалить topology-fallback из результата flood**

Сократить record:

```csharp
private sealed record FloodClassificationResult(
    HashSet<ElementId> Candidates,
    int AbsoluteRejected,
    int RatioRejected,
    int ColumnRejected);
```

В `CollectFloodCandidates` удалить `anyOutside`, оба добавления в него и вернуть:

```csharp
return new FloodClassificationResult(candidates, absoluteRejected, ratioRejected, columnRejected);
```

В `FindPerimeterElements` заменить участок после flood на:

```csharp
FloodClassificationResult flood = CollectFloodCandidates(footprints, grid);
HashSet<ElementId> candidates = flood.Candidates;
List<Element> perimeter = [.. elements.Where(element => candidates.Contains(element.Id))];
List<TopologyInputSegment> topologyInputs = BuildTopologyInputs(footprints, candidates);
TopologyBuildResult? topology = BuildTopology(topologyInputs, grid);

logger?.LogDebug(
    "Perimeter classification: selected={Selected}, absoluteRejected={AbsoluteRejected}, ratioRejected={RatioRejected}, columnRejected={ColumnRejected}",
    candidates.Count,
    flood.AbsoluteRejected,
    flood.RatioRejected,
    flood.ColumnRejected);

logger?.LogInformation("Perimeter collector: elements={Count}", perimeter.Count);
return new PerimeterFindResult(perimeter, grid, topology);
```

Удалить `anyOutsideByRawId`, `topologyConfirmedIds` и цикл добавления topology-элементов в `candidates`.

- [ ] **Step 3: Переиспользовать footprint-точки всех выбранных типов**

Заменить `BuildTopologyInputs`:

```csharp
private static List<TopologyInputSegment> BuildTopologyInputs(IReadOnlyList<Footprint> footprints, HashSet<ElementId> perimeterIds)
{
    var inputs = new List<TopologyInputSegment>();

    foreach (Footprint footprint in footprints)
    {
        if (!perimeterIds.Contains(footprint.Element.Id))
        {
            continue;
        }

        double dx = footprint.End.X - footprint.Start.X;
        double dy = footprint.End.Y - footprint.Start.Y;

        if ((dx * dx) + (dy * dy) < 1e-18)
        {
            continue;
        }

        var segment = new TopologySegment(
            GetRawElementId(footprint.Element.Id),
            new TopologyPoint(footprint.Start.X, footprint.Start.Y),
            new TopologyPoint(footprint.End.X, footprint.End.Y),
            new TopologyPoint(-dy, dx),
            footprint.IsColumnBox ? 0 : footprint.HalfWidth);
        inputs.Add(new TopologyInputSegment(segment, true));
    }

    return inputs;
}
```

Стены используют осевые footprint и половину ширины; колонны используют уже собранные стороны `BoundingBox` с topology-шириной 0; балки и линии разделения используют тесселированные `LocationCurve`.

- [ ] **Step 4: Проверить Task 1 сборкой R26**

Run:

```powershell
dotnet restore AutoDimensionModule/AutoDimensionModule.csproj --property:Configuration=Debug.R26
dotnet build AutoDimensionModule/AutoDimensionModule.csproj --configuration Debug.R26 --no-restore --verbosity minimal
```

Expected: exit 0, `Build succeeded`, 0 errors.

---

### Task 2: Собрать смешанный контур только из итоговых элементов

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs:20-219`
- Modify: `AutoDimensionModule/Services/PerimeterDimensionService.cs:12-31`
- Modify: `AutoDimensionModule/Core/PlanDimensionCoordinator.cs:45-50`

**Interfaces:**
- Consumes: `PerimeterFindResult.Elements` и `PerimeterFindResult.Topology` из Task 1.
- Produces: `PerimeterDimensionService.DrawDebugLines(View view, PerimeterFindResult perimeter, ILogger? logger = null)`.

- [ ] **Step 1: Выполнить обязательный impact-анализ**

Run GitNexus upstream impact для:

```text
PerimeterContourBuilder.Build
PerimeterContourBuilder.BuildFacadeContour
PerimeterContourBuilder.BuildFacadeSides
PerimeterDimensionService.DrawDebugLines
PlanDimensionCoordinator.Execute
```

Expected: зафиксированы callers, процессы и risk; HIGH/CRITICAL сообщается пользователю до правок.

- [ ] **Step 2: Ограничить каталог источников итоговым периметром**

Изменить `PerimeterContourBuilder.Build`:

```csharp
internal static BuildResult Build(PerimeterFindResult perimeter, View view, ILogger? logger = null)
```

Внутри создать только этот словарь:

```csharp
var elementsById = perimeter.Elements.ToDictionary(element => PerimeterElementFinder.GetRawElementId(element.Id));
```

Передавать `IReadOnlyDictionary<long, Element> elementsById` в `BuildFacadeContour` и `BuildFacadeSides` вместо `wallsById`.

- [ ] **Step 3: Использовать topology-ребро для не-стенных элементов**

Начало цикла `BuildFacadeSides` заменить на:

```csharp
foreach (TopologyOrientedEdge oriented in cycle.Edges)
{
    if (!elementsById.TryGetValue(oriented.Segment.SourceId, out Element? element))
    {
        logger?.LogWarning("Контур периметра: элемент {ElementId} для topology-ребра не найден", oriented.Segment.SourceId);
        return ([], axisFallbacks);
    }

    TopologyPoint planarDirection = (oriented.End - oriented.Start).Normalize();

    if (element is not Wall wall)
    {
        sides.Add(new PlanarContourSide(oriented.Start, planarDirection, oriented.Start, oriented.End));
        continue;
    }

    XYZ direction = ToXyz(planarDirection);
```

Оставшуюся фасадную логику выполнять для `wall`. Колонны сохраняют стороны BBox, балки и линии разделения — свои тесселированные кривые.

- [ ] **Step 4: Удалить доступ отрисовки к полному `collected`**

В `PerimeterDimensionService` заменить API и вызов builder:

```csharp
public static int DrawDebugLines(View view, PerimeterFindResult perimeter, ILogger? logger = null)
{
    if (perimeter.Grid is null)
    {
        logger?.LogWarning("Контур периметра: flood-fill сетка недоступна");
        return 0;
    }

    PerimeterContourBuilder.BuildResult result = PerimeterContourBuilder.Build(perimeter, view, logger);
```

Остальную логику метода сохранить. В `PlanDimensionCoordinator.Execute` вызвать:

```csharp
perimeterDrawn = PerimeterDimensionService.DrawDebugLines(view, perimeterFindResult, logger);
```

- [ ] **Step 5: Проверить Task 2 сборкой R26**

Run:

```powershell
dotnet restore AutoDimensionModule/AutoDimensionModule.csproj --property:Configuration=Debug.R26
dotnet build AutoDimensionModule/AutoDimensionModule.csproj --configuration Debug.R26 --no-restore --verbosity minimal
```

Expected: exit 0, `Build succeeded`, 0 errors.

---

### Task 3: Синхронизировать документацию и проверить все Revit-конфигурации

**Files:**
- Modify: `Docs/AutoDimension.md:39-48,139-166,337-374`
- Modify: `AutoDimensionModule/AGENTS.md:21-32`
- Modify: `Docs/superpowers/specs/2026-08-03-perimeter-elements-topology-design.md:27-42`

**Interfaces:**
- Consumes: итоговый поток Tasks 1-2.
- Produces: однозначное описание flood-only состава периметра и mixed topology debug-контура.

- [ ] **Step 1: Обновить пользовательское описание**

В `Docs/AutoDimension.md` удалить `topologyConfirmed` и topology fallback. Описание шага 1c:

```markdown
### 3. Нарисовать контур периметра (шаг 1c)

После окончательного flood-отбора уже собранные точки только выбранных элементов используются для построения замкнутого внешнего контура. Стены рисуются по наружным фасадным граням, колонны — по сторонам BoundingBox, балки и линии разделения помещений — по их кривым. Если фасадную грань стены получить нельзя, используется её осевая геометрия. Topology не добавляет элементы в периметр и не учитывает отклонённые flood-элементы.
```

В техническом разделе указать: `TopologyBuilder` получает только сегменты итоговых элементов и используется исключительно для шага 1c.

- [ ] **Step 2: Обновить модульную карту и design spec**

В `AutoDimensionModule/AGENTS.md` заменить роли:

```markdown
| `Services/PerimeterElementFinder.cs` | Flood-only поиск периметра + topology по итоговым элементам |
| `Services/PerimeterContourBuilder.cs` | Debug-контур из стен, колонн, балок и линий разделения |
```

В design spec удалить регрессионные и смешанные тестовые сценарии. Раздел проверки должен содержать только форматирование, сборки R19/R23/R26, GitNexus scope и ручную проверку инварианта `SourceId ⊆ Elements` по коду.

- [ ] **Step 3: Проверить отсутствие старой семантики**

Run:

```powershell
rg -n "topologyConfirmed|узкий fallback|подтверждает недоэкспонированные" AutoDimensionModule Docs GeometryUtils
```

Expected: совпадения допустимы только в design/plan как описание удаляемого поведения; рабочая документация и код совпадений не содержат.

- [ ] **Step 4: Выполнить форматирование и обязательные сборки**

Run последовательно:

```powershell
dotnet restore RevitBIMFusion.sln
dotnet format RevitBIMFusion.sln --no-restore --verbosity normal
dotnet format RevitBIMFusion.sln --verify-no-changes --no-restore --verbosity quiet

foreach ($configuration in 'Debug.R19','Debug.R23','Debug.R26') {
    dotnet restore RevitBIMFusion.sln --property:Configuration=$configuration
    dotnet build RevitBIMFusion.sln --configuration $configuration --no-restore --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw "Build failed: $configuration" }
}
```

Expected: format verify exit 0; три сборки exit 0 и 0 errors.

- [ ] **Step 5: Выполнить итоговую проверку области**

Проверить diff: topology создаётся после flood, `BuildTopologyInputs` пропускает невыбранные footprint, `PerimeterContourBuilder` читает только `perimeter.Elements`, повторного чтения Revit-геометрии нет.

Run GitNexus:

```text
detect_changes({ scope: "compare", base_ref: "master", repo: "RevitBIMFusion" })
```

Expected: затронуты только процессы поиска периметра, topology и debug-контура; неожиданные процессы разбираются до завершения.

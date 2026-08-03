# Direct Perimeter Topology Contour Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Рисовать красный замкнутый контур непосредственно по `Start`/`End` внешнего topology-цикла, построенного только из уже найденных периметральных элементов.

**Architecture:** `PerimeterElementFinder` и состав `PerimeterFindResult.Elements` не изменяются. `PerimeterContourBuilder` преобразует каждое упорядоченное topology-ребро непосредственно в Revit `Line`, не ищет фасады и не запускает повторное осевое или геометрическое построение.

**Tech Stack:** C# latest, Autodesk Revit API, net47/net48/net8.0-windows7.0, GitNexus.

## Global Constraints

- Не создавать и не запускать тесты.
- Не менять состав найденных периметральных элементов.
- Не читать геометрию элементов повторно.
- Не использовать фасадный, осевой или иной геометрический fallback.
- Каждая красная линия должна соответствовать одному ребру внешнего topology-цикла.
- Некорректное ребро отклоняет весь контур с одной диагностикой.
- Код должен собираться в `Debug.R19`, `Debug.R23`, `Debug.R26`.

---

### Task 1: Прямое преобразование topology-цикла

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs`
- Modify: `AutoDimensionModule/Services/PerimeterDimensionService.cs`

**Interfaces:**
- Consumes: `PerimeterFindResult.Topology.ExteriorCycle.Edges`.
- Produces: `BuildResult(List<Line> Lines, TopologyStats Topology)`.

- [x] **Step 1: Упростить `PerimeterContourBuilder.Build`**

Сохранить проверку отсутствующего `ExteriorCycle`. Для найденного цикла пройти `cycle.Edges` в исходном порядке и для каждого ребра создать точки на отметке вида:

```csharp
XYZ start = new(oriented.Start.X, oriented.Start.Y, view.Origin.Z);
XYZ end = new(oriented.End.X, oriented.End.Y, view.Origin.Z);
```

До `Line.CreateBound` проверить `XYZ.IsWithinLengthLimits` и длину относительно `view.Document.Application.ShortCurveTolerance`. При нарушении вернуть пустой результат и записать предупреждение с индексом и `SourceId`.

- [x] **Step 2: Удалить fallback-код**

Удалить `FacadeKey`, `GraphStats`, `ContourGeometry`, `BuildFacadeContour`, `BuildAxisContour`, `BuildContour`, `BuildFacadeSides`, преобразования фасадных граней и зависимость от `PlanarContourBuilder`. Оставить один результат:

```csharp
internal sealed record BuildResult(List<Line> Lines, TopologyStats Topology);
```

- [x] **Step 3: Упростить итоговый лог**

В `PerimeterDimensionService.LogDebugContourSummary` брать статистику из `result.Topology`, удалить `фасадFallback` и `geometry`, оставить количество topology-сторон и реально нарисованных линий.

---

### Task 2: Синхронизация документации

**Files:**
- Modify: `Docs/AutoDimension.md`
- Modify: `AutoDimensionModule/AGENTS.md`

**Interfaces:**
- Consumes: поведение Task 1.
- Produces: однозначное описание прямого topology-контура без fallback.

- [x] **Step 1: Обновить описание шага 1c**

Указать, что красные линии создаются напрямую из последовательных `Start`/`End` внешнего цикла уже найденных элементов. Удалить описание фасадных граней и осевого fallback.

- [x] **Step 2: Обновить карту модуля**

Описать `PerimeterContourBuilder` как прямой адаптер topology-рёбер в замкнутый набор Revit-линий.

---

### Task 3: Проверка

**Files:**
- Verify: все изменённые файлы.

**Interfaces:**
- Consumes: Tasks 1-2.
- Produces: проверенный diff и сборки поддерживаемых конфигураций.

- [x] **Step 1: Проверить отсутствие fallback-семантики**

Run:

```powershell
rg -n "FacadeAxisFallbacks|ContourGeometry|BuildFacadeContour|BuildAxisContour|фасадFallback|geometry=" AutoDimensionModule Docs/AutoDimension.md
```

Expected: совпадений в рабочем коде и пользовательской документации нет.

- [x] **Step 2: Форматировать изменённые C# файлы**

Run `dotnet format` для решения и проверить `git diff --check`.

- [x] **Step 3: Собрать поддерживаемые конфигурации**

Run последовательно:

```powershell
dotnet build RevitBIMFusion.sln --configuration Debug.R19 --verbosity minimal
dotnet build RevitBIMFusion.sln --configuration Debug.R23 --verbosity minimal
dotnet build RevitBIMFusion.sln --configuration Debug.R26 --verbosity minimal
```

Expected: три сборки завершаются с 0 errors.

- [x] **Step 4: Проверить область изменений**

Выполнить GitNexus `detect_changes` для всех незакоммиченных изменений. Ожидаемая область — построение и отрисовка debug-контура DIM; неожиданные процессы разбираются до завершения.

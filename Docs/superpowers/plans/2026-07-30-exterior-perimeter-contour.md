# Exterior Perimeter Contour Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Заменить эвристическое соединение красных линий точным замкнутым контуром по наружным подотрезкам стен без диагональных скосов.

**Architecture:** Новый `PerimeterContourBuilder` разделяет кандидатные стены в точках пересечений и переходов flood-fill, строит граф наружных подотрезков, удаляет тупиковые ветви и выбирает крупнейший внешний цикл. `PerimeterDimensionService.DrawDebugLines` только рисует возвращённые стороны красными `DetailCurve`; production-размеры остаются без изменений.

**Tech Stack:** C#, Autodesk Revit API (`Wall`, `Line`, `XYZ`, `View`), существующие `GridFloodFill`, `WallFaceReferenceHelper`, `PlanDebugLineHelper`.

## Global Constraints

- Контур используется только в debug-ветке.
- Стены обрабатываются по подотрезкам, а не целиком.
- Внутренние тупиковые ветви исключаются.
- Выступы, отступы и короткие одиночные стороны сохраняются.
- Диагональные соединители не создаются.
- При неоднозначной геометрии частичный контур не рисуется.
- Пояснительные комментарии в коде пишутся на русском.

---

### Task 1: Построитель внешнего цикла

**Files:**
- Create: `AutoDimensionModule/Services/PerimeterContourBuilder.cs`

**Interfaces:**
- Consumes: `IReadOnlyList<Wall> candidateWalls`, `IReadOnlyList<Wall> allWalls`, `GridFloodFill outsideGrid`, `View view`, `ILogger? logger`.
- Produces: `List<Line> Build(...)` — упорядоченные стороны одного замкнутого фасадного контура.

- [ ] **Step 1: Собрать точки разбиения стен**

Для каждой прямой кандидатной стены добавить параметры `0` и `1`, параметры пересечений с прямыми стенами активного вида и границы grid-интервалов длиной не более `outsideGrid.CellSize`.

- [ ] **Step 2: Оставить наружные подотрезки**

Для каждого интервала проверить середину на расстоянии `outsideGrid.ProbeOffset(wall.Width / 2)` с обеих сторон оси. Сохранить интервал, если хотя бы одна проба находится в `Outside`. После построения цикла определить наружную нормаль по ориентации обхода и повторно проверить её grid-пробой.

- [ ] **Step 3: Построить и очистить граф**

Объединить концы подотрезков в вершины с допуском `PlanDimensionThresholds.EndpointGapMm`. Рекурсивно удалить активные рёбра у вершин степени `0` или `1`. Компоненты, в которых после очистки степень вершины отличается от `2`, не считать циклами.

- [ ] **Step 4: Выбрать внешний цикл**

Обойти каждую компоненту степени `2`, проверить согласованный знак наружной нормали относительно направления обхода и вычислить площадь по формуле shoelace. Выбрать цикл с максимальной абсолютной площадью.

- [ ] **Step 5: Перенести цикл на фасадные линии**

Для каждого ориентированного ребра получить наружную фасадную плоскость через `WallFaceReferenceHelper.TryGetFacadeFaceByOutwardAxis`. Построить линию в плоскости вида по направлению стены. Соседние коллинеарные стороны объединить; непараллельные стороны соединить точкой пересечения их бесконечных линий. Если параллельные стороны неколлинеарны или грань не найдена, вернуть пустой результат.

- [ ] **Step 6: Вернуть стороны без скосов**

Создать `Line.CreateBound(corners[index], corners[(index + 1) % corners.Count])` для каждой пары последовательных углов. Отбросить только вырожденные стороны короче `1e-9` фута и проверить совпадение последней точки с первой по циклическому построению.

---

### Task 2: Подключить контур к debug-отрисовке

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterDimensionService.cs`

**Interfaces:**
- Consumes: `PerimeterContourBuilder.Build(...)`.
- Produces: красные `DetailCurve` только для сторон замкнутого контура.

- [ ] **Step 1: Удалить прежнюю эвристику**

Удалить `DrawClosedContour`, `OrderContourLines`, `FindMinimumCycleOrientation`, `GetContourStart`, `GetContourEnd` и `TryDrawContourConnection`.

- [ ] **Step 2: Построить контур из стен**

В `DrawDebugLines` получить кандидатные стены из `perimeter`, все прямолинейные стены из `collectedForCentroid`, проверить `outsideGrid` и вызвать:

```csharp
List<Line> contour = PerimeterContourBuilder.Build(candidateWalls, allWalls, outsideGrid, view, logger);
```

- [ ] **Step 3: Нарисовать результат**

Нарисовать каждую сторону через `PlanDebugLineHelper.TryDraw` с `_perimeterColor` и `PlanDebugLineHelper.DefaultWeight`. Если построитель вернул пустой список, записать warning и не рисовать исходные `DimensionLine`.

---

### Task 3: Проверка

**Files:**
- Verify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs`
- Verify: `AutoDimensionModule/Services/PerimeterDimensionService.cs`

- [ ] **Step 1: Проверить diff**

Run: `git diff --check`

Expected: exit code `0`.

- [ ] **Step 2: Собрать доступную Revit-конфигурацию**

Run: `dotnet restore RevitBIMFusion.sln --force-evaluate -p:Configuration=Debug.R26`

Run: `dotnet build RevitBIMFusion.sln --configuration Debug.R26 --no-restore`

Expected: `0 Error(s)`.

- [ ] **Step 3: Проверить область изменений**

Run: `detect_changes({ scope: "unstaged", repo: "RevitBIMFusion" })`

Expected: изменения ограничены `PerimeterContourBuilder`, debug-веткой `PerimeterDimensionService` и документацией; риск не выше `MEDIUM`.

- [ ] **Step 4: Передать сценарии ручной проверки**

Проверить в Revit прямоугольник, Г-/П-образный план, короткий выступ, глубокий отступ, внутреннюю тупиковую стену и стену, которая только наполовину граничит снаружи.

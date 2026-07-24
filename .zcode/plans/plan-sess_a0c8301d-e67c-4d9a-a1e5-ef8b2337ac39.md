## Цель

Перевести алгоритм авто-размеров с привязки «стена → крайняя ось Grid» (вариант, теряющий стены на L/T/U-планах) на кластеризацию стен по колинеарности (вариант 4). После изменения **все стены периметра** здания должны попасть в размерные цепочки, по одной цепочке на каждую прямую линию фасада.

## Решённые требования

- Вход алгоритма: **только стены периметра**, определяемые **геометрически** (ray-escape), без `WallType.Function`.
- Референсы размерной цепочки: **только грани стен**. Оси Grid не участвуют ни в кластеризации, ни в размере.
- Если периметрных стен <2 на каком-то кластере — цепочка для него не строится (нужен ≥1 размер = ≥2 граней).

## Новый пайплайн (`PlanDimensionCoordinator.Execute`)

```
1. Собрать все стены вида (как сейчас, CollectElements.OfClass<Wall>)
2. Оставить только периметрные → WallPerimeterFilter.Filter(allWalls)        [НОВОЕ]
3. Разбить на колинеарные группы → WallCollinearClusterer.Cluster(perimeter) [НОВОЕ]
4. Для каждой группы с ≥2 стенами → DimensionService.TryCreateChain(...)     [ИЗМЕНЁН]
```

## Изменения файлов

### 1. НОВЫЙ `RevitUtils/Helpers/VectorHelper.cs` — добавить 2D-пересечение отрезков

Стандартный тест на пересечение двух отрезков в плоскости XY (orientation test), ~15 строк. Чистая геометрия, место ему в `VectorHelper` рядом с `DistanceToLine`.

```csharp
/// <summary>Пересекаются ли два отрезка в плоскости XY (Z игнорируется).</summary>
public static bool SegmentsIntersect2D(XYZ a1, XYZ a2, XYZ b1, XYZ b2) { ... }
```

### 2. НОВЫЙ `DimensionModule/Services/WallPerimeterFilter.cs`

Статический класс, статический метод `Filter(IList<Wall> walls, ILogger? logger = null) → List<Wall>`.

**Алгоритм ray-escape** (проверен на L-плане скриншота — корректно берёт re-entrant стены):
- Для каждой стены `W` (с `LocationCurve`-`Line`): midpoint `M`, направление `wall.Orientation` (outward-нормаль, уже доверяется кодом в `DimensionService.cs:36`).
- Луч: `origin = M`, `direction = Orientation`, длина = диагональ габарита всех стен (гарантированно выходит за здание).
- Если луч **не пересекает** ни одну другую стену (`SegmentsIntersect2D` против каждой `LocationCurve`) → стена периметрная.
- Пропускает саму себя и стены, не пересекающие луч (параллельные).

Лог: `Perimeter filter: {Exterior}/{Total} walls on perimeter ({Interior} interior filtered out)`.

**Ограничение (отметить `// ponytail:`):** луч-тест — эвристика; внутренняя стена с нормалью, указывающей в дверной проём/разрыв, может ложно определиться как периметрная. Для типовых ортогональных планов (как на виде из лога) работает корректно. Если понадобится строгий определитель — строить контур здания (concave hull), что требует отдельной зависимости.

### 3. НОВЫЙ `DimensionModule/Services/WallCollinearClusterer.cs`

Статический класс, `Cluster(IList<Wall> walls, ILogger? logger = null) → List<(XYZ Direction, List<Wall> Walls)>`.

Двухуровневая группировка:
1. **По направлению** — переиспользует `VectorHelper.CanonicalGridDirection` + `IsParallel` (допуск 5°, как в `GridDirectionClusterer`). Даёт ~2 группы для ортогонального плана (горизонталь/вертикаль).
2. **Внутри направления — по перпендикулярному смещению** — сортировка по `midpoint · outwardAxis`, разрез на группы где разрыв > `CollinearGapMm` (константа ~100 мм: стены на одном фасаде в пределах допуска модели, стены разных параллельных линий — раздельно).

Лог: `Cluster [{X},{Y}]: {Groups} collinear groups ({Counts})`.

### 4. ИЗМЕНИТЬ `DimensionModule/Core/PlanDimensionCoordinator.cs`

Переписать тело `Execute`: собрать стены → `WallPerimeterFilter.Filter` → `WallCollinearClusterer.Cluster` → в транзакции для каждой группы вызвать `DimensionService.TryCreateChain`. Сбор осей Grid, `ExtremeGridFinder`, `proximity`, `gridsSkipped` — убрать (оси больше не нужны). Финальный лог и `TaskDialog` сохранить.

### 5. ИЗМЕНИТЬ `DimensionModule/Services/DimensionService.cs`

`TryCreateChain` сейчас принимает `Line gridLine` и ставит линию размера по координате оси. Заменить сигнатуру:

```
было: TryCreateChain(doc, view, elements, gridLine, logger)
стало: TryCreateChain(doc, view, walls, wallAxis, logger)
```

Внутри: `gridOffsetCoord` (координата оси «поперёк») заменить на `wallOffsetCoord` — среднее `midpoint · outwardAxis` по стенам кластера (они колинеарны, значения ~равны). Остальная логика (outwardSign по `Orientation` первой стены, exterior-грани через `HostObjectUtils.GetSideFaces`, сортировка по проекции на `wallAxis`, отступ 1200 мм, `NewDimension`) — без изменений.

### 6. УДАЛИТЬ устаревшие файлы

Вариант 4 делает их ненужными (выбран пользователем явно — это не откат по инициативе, а смена алгоритма; вызывает их только `PlanDimensionCoordinator`):
- `DimensionModule/Services/ExtremeGridFinder.cs`
- `DimensionModule/Services/WallGridMatcher.cs`
- `DimensionModule/Services/GridDirectionClusterer.cs` (после удаления `ExtremeGridFinder` становится мёртвым)

### 7. Обновить `DimensionModule/AGENTS.md`

Там зафиксировано устаревшее описание (`DimensionResult`, привязка к осям). Синхронизировать с новой схемой «периметр → колинеарные кластеры → грани стен».

## Проверка

Тестового проекта в репо нет, фреймворки запрещены. Оставлю один inline-чек под `#if DEBUG` с русским `// WHY:` — на `WallCollinearClusterer` (детерминированная геометрия, не требует Revit): подать 4 стенки прямоугольника + 2 стенки L-выступа, проверить число групп и состав. Для `WallPerimeterFilter` (нужен `Wall`/`LocationCurve` из Revit) inline-чек невозможен — проверяется ручным запуском команды на виде `-01 Подвал` из лога и сверкой: ожидается, что все стены периметра L-здания получат размеры, число размеченных стен приблизится к полному периметру (раньше 28/56).

После реализации — прогон `/build-all-revit` (net47/net48/net8.0), все три TFM должны собираться.

## Что НЕ делаю

- Не добавляю оси Grid в размерные линии (выбрано «только грани стен»).
- Не фильтрую по `WallType.Function` (явно отвергнуто).
- Не строю concave hull / не тяну геометрическую зависимость — ray-escape достаточно для типовых планов; отмечу потолок комментарием `ponytail:`.

## Цель
Замкнуть периметральный контур через **продление осей стен + пересечение с непараллельными соседями**, вместо текущего жадного поиска замкнутой цепи (`WallContourBuilder`). Это проще, детерминированнее и не ломается на многослойных фасадах.

## Решённые параметры
- **Слияние параллельных**: Δperp ≤ 300 мм (`PerimeterGridCellMm`) + касание/перекрытие проекций вдоль оси в пределах `touchGap`. Сливает слои западного фасада (Δ=130); восточный Δ=350 — нет, но его слои склеит шаг продления (пересечения с перпендикулярными стенами создадут углы, разделяющие слои).
- **Продление**: каждый конец сегмента ищет пересечение с ближайшим непараллельным сегментом в пределах **5000 мм** (новая константа `ContourRayMaxExtensionMm`).
- **Замыкание**: пересечение бесконечных прямых двух сегментов принимается как угол, если расстояние от точки до концов обоих сегментов ≤ 5000 мм. Сегменты обрезаются/продлеваются до угловых точек, затем упорядочиваются в полигон.

## Изменения

### 1. `GeometryUtils/PlanarMath.cs` — добавить `LineIntersection`
Новый метод пересечения двух бесконечных прямых (через параметры):
```csharp
public static TopologyPoint? LineIntersection(
    TopologyPoint leftStart, TopologyPoint leftDirection,
    TopologyPoint rightStart, TopologyPoint rightDirection,
    double parallelEpsilon);
```
Возвращает точку пересечения прямых или `null` (параллельны). Использует 2D cross-product: `denom = leftDir.Cross(rightDir)`; если `|denom|≤parallelEpsilon` → null; иначе `t = (rightStart-leftStart).Cross(rightDir)/denom`, точка = `leftStart + leftDir*t`.

### 2. `GeometryUtils/WallContourRayCloser.cs` (новый файл)
Замена `WallContourBuilder` на новый алгоритм. Один метод:
```csharp
public static WallContourBuildResult Close(
    IReadOnlyList<WallContourSourceSegment> segments,
    double maxExtension,
    double tolerance);
```
Алгоритм:
1. Для каждой пары непараллельных сегментов — найти точку пересечения прямых через `PlanarMath.LineIntersection`. Если она существует и расстояние до концов каждого сегмента ≤ `maxExtension` — записать как «угол-кандидат» для обоих сегментов.
2. Для каждого сегмента собрать его углы-кандидаты. Оставить **ближайший к каждому концу** (два угла на сегмент — левый и правый по параметру вдоль оси). Сегменты без двух углов — отбросить (висящие).
3. Обрезать/продлить каждый сегмент до его двух углов → ребро `(corner1, corner2, Wall, sourceId, wallDir)`.
4. Упорядочить рёбра в замкнутый полигон через общие угловые точки (по координатам с допуском `tolerance`). Если осталась висящая цепь — вернуть `Failure("контур не замкнулся после продления лучей")`.
5. Статистика: `natural` = сегменты, чьи концы уже совпадали с углами (расстояние ≤ tolerance), `gap` = продлённые в пределах naturalGap=300, `fallback` = продлённые дальше.

Возвращает тот же `WallContourBuildResult(Edges, Stats, FailureReason)` — consumer `PerimeterContourBuilder` не меняется.

### 3. `AutoDimensionModule/Core/DimensionThresholds.cs`
Добавить константу:
```csharp
/// <summary>Максимальное продление конца сегмента при поиске пересечения с непараллельной стеной для замыкания контура.</summary>
public const double ContourRayMaxExtensionMm = 5000.0;
```

### 4. `AutoDimensionModule/Services/PerimeterElementFinder.cs`
Меняю вызов merger: теперь слияние параллельных с `touchGap` (Δperp≤300, касание≤300):
```csharp
return WallContourSegmentMerger.MergeCollinearOverlapping(
    segments,
    UnitManager.MmToFoot(DimensionThresholds.PerimeterGridCellMm),   // Δperp≤300
    UnitManager.MmToFoot(DimensionThresholds.ContourVertexMergeMm),  // touchGap≤300
    1e-9);
```
Возвращаю `touchGap` в сигнатуру merger (раньше убрал — верну, это правильный критерий для параллельных).

### 5. `GeometryUtils/WallContourSegmentMerger.cs`
Вернуть параметр `touchGap` в `MergeCollinearOverlapping` и `MergeBucket` (для параллельных — касание/перекрытие, как ты предложил). Кластеризация — anchor-based с Δperp≤300 от опорной, как в текущей версии, просто в `MergeLayer` вместо строгого перекрытия — перекрытие или касание (`gap ≤ touchGap`).

### 6. `AutoDimensionModule/Services/PerimeterContourBuilder.cs`
Заменяю вызов:
```csharp
WallContourBuildResult contour = WallContourRayCloser.Close(
    sources,
    UnitManager.MmToFoot(DimensionThresholds.ContourRayMaxExtensionMm),
    GeometryTolerance);
```
Логика валидации рёбер (параллельность, ShortCurveTolerance, XYZ limits) остаётся без изменений.

### 7. `GeometryUtils/WallContourBuilder.cs` + `WallContourModels.cs`
- `WallContourBuilder` — удалить (заменён на `WallContourRayCloser`). Оставить класс временно закомментированным? Нет — удалить полностью, он не используется.
- `WallContourModels.cs`: `WallContourBreakInfo`, `WallContourBreakReason`, `Breaks` — удалить (диагностика обрыва цепи больше не нужна, алгоритм детерминированный). Оставить `WallContourEdge`, `WallContourEdgeKind`, `WallContourStats`, `WallContourBuildResult`, `WallContourSourceSegment`.
- `PerimeterContourBuilder.LogBreakInfo` — удалить (нет больше `Breaks`).

### 8. Удалить `LogSourceSegments`
Уже удалён в предыдущей итерации — подтвердить, что его нет.

## Что НЕ трогается
- `PerimeterElementFinder` — flood-fill, классификация стен, подготовка сегментов (кроме финального вызова merger).
- `PerimeterDimensionService.DrawDebugLines`, `PerimeterFindResult`.
- Поиск периметра, Room Bounding, Room-сервисы, шаг 2b/2c/2d.

## Файлы
1. `GeometryUtils/PlanarMath.cs` — +`LineIntersection` (~15 строк).
2. `GeometryUtils/WallContourRayCloser.cs` — новый (~120 строк).
3. `GeometryUtils/WallContourSegmentMerger.cs` — вернуть `touchGap`, anchor+касание.
4. `GeometryUtils/WallContourBuilder.cs` — удалить.
5. `GeometryUtils/WallContourModels.cs` — убрать `BreakInfo`/`BreakReason`/`Breaks`.
6. `AutoDimensionModule/Core/DimensionThresholds.cs` — +`ContourRayMaxExtensionMm`.
7. `AutoDimensionModule/Services/PerimeterElementFinder.cs` — обновить вызов merger (с touchGap).
8. `AutoDimensionModule/Services/PerimeterContourBuilder.cs` — `WallContourRayCloser.Close` вместо `Build`, убрать `LogBreakInfo`.

## Ожидаемый эффект
- 71 стена → ~40 сегментов после слияния параллельных (Δ≤300, касание≤300).
- Замыкание через пересечения прямых: каждый угол = точка пересечения осей двух непараллельных стен. Детальный контур с правильными изломами, без «грубого треугольника».
- На твоём плане должен нарисоваться правильный многоугольник этажа.

## Проверка
1. `dotnet build GeometryUtils` + `dotnet build AutoDimensionModule -c Debug.R26`.
2. Перезапуск Auto Dimension → `Шаг 1c debug`: `natural/gap/fallback > 0`, `нарисовано = N/N`, `периметр = N > 0`.
3. Если контур не замкнётся → вернуть `LogBreakInfo`-аналог: лог висящих сегментов (нет угла с одного конца) с координатами и расстоянием до ближайшего непараллельного соседа. Но ожидается, что замкнётся.
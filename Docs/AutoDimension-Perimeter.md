# Наружный периметр — алгоритм

Поиск и образмеривание наружного замкнутого контура. Конвейер: `PlanDimensionCoordinator.Execute` на активном Floor Plan. **01 Контур** — наружная грань, **02 Периметр** — отступ `PerimeterOffsetMm` по `Perpendicular` наружу здания. Знак ставит `PerimeterEdgeOuterFace`; по нему же идут отступ, штрих и текст размера. Сторона — `DimLine` с `Geometry` (`CreateBound`, затем `CreateOffset`). Дотягивание, отсев и слияние периметра — общие шаги плана. Вес — лучший из `BoundaryElementId` стороны, сегментов нет: [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md). Пороги — `DimensionThresholds`.

Пустой контур (`perimeterLines.Count == 0`) — `DimensionResult.Failure("No exterior perimeter elements found.")`, помещения не обрабатываются. Проём в наружной стене шире ячейки сетки без окна или двери пропускает заливку внутрь. Квадратная колонна осевой линии не даёт, но штампуется в сетку и входит в ссылки размера.

---

## Шаги

```
1. ViewHelper.CollectVisibleElements
   └── временная TX с RollBack: снять обрезку, шаблон и скрытые категории
   └── OST_Walls, OST_StructuralColumns, OST_RoomSeparationLines

2. PerimeterElementFinder
   └── сетка → BFS снаружи → фасадный пакет

3. PerimeterContour
   └── боксинг дуг → выравнивание тонких слоёв → слияние осей → сопряжение углов
   └── сдвиг на наружную грань и замыкание
   └── Id частями хорды и квадратом пробника в углах, без сегментов
   └── PerimeterContourOffset
```

Размеры — общий [`PlanLineDimensioner`](AutoDimension.md#создание-размера-planlinedimensioner). Эталон текста — [видимость слоёв](AutoDimension.md#видимость-слоёв).

### Сетка и фасад

`GridFloodFill`: ячейка `PerimeterGridCellMm`, запас `PerimeterGridMarginMm`. Стены штампуются полосой толщины, колонны — габаритом. Заливка идёт от краёв сетки. Грань наружная, если контакт с внешней зоной длиннее `min(PerimeterMinFacadeLengthMm, длина оси)`. `PerimeterFacadePack` ищет касающиеся параллельные стены вглубь до `PerimeterFacadeMaxWythes` слоёв. Колонны входят в проверку и пакет внутрь не распространяют. Ось строится у стены и у колонны с отношением сторон ≥ `ColumnAxisMinAspectRatio`.

### Контур

1. `WallContourCurveBoxer` заменяет дугу касательной или хордой.
2. `WallContourThickGuide`: слой тоньше `PerimeterContourGuideMinWidthMm` выравнивается по оси стены не тоньше этого порога, если угол осей ≤ `ContourParallelToleranceDeg`.
3. `WallContourSegmentMerger`: поперечный зазор ≤ `ContourCollinearPerpMm` и продольный ≤ `CollinearGapMm`.
4. `WallContourRayCloser`: лучи смежных сторон при `|sin| ≥ ContourMinTurnSin`, вылет до `ContourRayMaxExtensionMm`. Короткий участок в пределах `ContourParallelStubMaxDeg` от более длинной почти параллельной оси и с |Δperp| ≤ `ContourCollinearPerpMm` снимается. Незамкнутый контур `WallContourTipStitcher` сшивает снова: сначала вылет до `ContourFacadeExtendMaxMm` по стенам стороны, затем до `ContourRayMaxExtensionMm` по не отброшенным участкам. Торцы непараллельных осей сходятся в пересечении осей. Перемычка `GapConnector` остаётся между параллельными осями.
5. `PerimeterEdgeOuterFace`: сторона встаёт на самую дальнюю наружу грань среди параллельных стен толщиной ≥ `PerimeterContourGuideMinWidthMm` в пределах `ContourCollinearPerpMm`, с перекрытием вдоль оси. Стена короче `PerimeterContourGuideMinLengthMm` грань не задаёт, пока есть более длинная; все короче — самая длинная, при равенстве — грань дальше наружу. Смещённые стороны продлеваются до пересечения.

Наружу решает сетка: точки вдоль стороны (шаг ячейки, не больше 16) голосуют в обе стороны до `ContourCollinearPerpMm` плюс штамп самой толстой стены. Сторона, где наружная ячейка ближе, получает голос (`GridFloodFill.OutsideSideVote`). `OutwardNormal` оставляет `Z × Direction` или разворачивает его. Сетка не решила — геометрический центроид; на уступе фасада он переворачивает знак.

6. `RoomBoundaryElementProbe.Pieces`: сторона делится как хорда отделки. Уникальные Id частей и `SourceId` ребра — `AdoptedBoundaryElementIds` и `DimensionElementIds`. В вершине, где соседние стороны не коллинеарны, тот же квадрат `BoundaryIdPlanProbeSizeMm`: центр в углу. Обе стороны получают все стены и колонны, чей габарит пересекает квадрат и которые пробник считает кандидатами (параллельна или перпендикулярна стороне). Середина части оставляет только ближайший хост. Поэтому все слои пирога стороны (обшивка, утеплитель, несущая — любой толщины) даёт `PerimeterEdgeOuterFace` (`OuterEdge.LayerIds`): параллельные стены пакета в пределах `ContourCollinearPerpMm` с перекрытием вдоль оси, тот же отбор, что у грани, без порога толщины. Параллельный слой, снятый в шаге 4 как короткий участок, в Id стороны всё равно входит. Перемычке `GapConnector` слои не передаются. Вес — сведённый по всему этому списку (`Combine`, как у помещений). `PerimeterHostId` — стена этого веса; при равенстве остаётся `SourceId`. Нет Id — Auxiliary, хост 0. После шага, который дописал Id, вес считается заново. В размер уходит тот же уникальный список.
7. `PerimeterContourOffset` переносит сторону на `PerimeterOffsetMm` по уже известному `Perpendicular`. Базис тот же, меняется `PerpOffset`.

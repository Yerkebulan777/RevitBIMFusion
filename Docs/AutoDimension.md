# Авторазмеры наружных стен

Команда ribbon **Auto Dimension** (`AutoDimensionCommand` → `AutoDimensiondHandler` → `PlanDimensionCoordinator`).
Работает только на **активном виде плана**. Оси Grid **не участвуют**.

> **На этом этапе** команда **выделяет** наружные элементы периметра, **ставит размерные цепочки
> по периметру** (Building Coder: iterate faces + `ComputeReferences`) и **размеры в помещениях**
> (отладка или production).

## Конвейер (текущий)

```mermaid
flowchart LR
  A[PlanViewElementCollector] --> B[PerimeterElementFinder]
  B --> C[WallCollinearClusterer]
  C --> D[PerimeterDimensionService]
  B --> E[Selection.SetElementIds]
  B --> RB[RoomBoundingFilter]
  RB --> R[GetRoomsOnLevel]
  R --> F[Collect + RoomLineMerger]
  F --> G[RoomOffsetLineBuilder]
  G --> H{UseDebugLines?}
  H -->|да| I[RoomDimensionService.DrawDebugLines]
  H -->|нет| J[RoomDimensionService.CreateChains]
```

`PerimeterElementFinder` один раз строит модульный `GridFloodFill` и чистую 2D-топологию
тесселированных стен. Оба результата передаются дальше в `PerimeterFindResult`.

## Шаг 0 — сбор геометрии (`PlanViewElementCollector`)

По **активному виду** (`CollectElements(view.Id)` + категории), **без** фильтра по `GenLevel`.
Перед сбором команда **временно** отключает crop box (`CropBoxActive = false`) — иначе элементы за
пределами обрезки не попадают в `CollectElements(view.Id)`. Скрытые на виде элементы при
этом всё равно участвуют в разметке grid и могут попасть в периметр.

**Откат VG к исходному состоянию.** Для надёжного сбора периметра `CollectAndPrepare`
временно (на время сбора) открывает скрытые категории из `_categories` и снимает шаблон вида.
Сразу после `CollectElements` состояние возвращается обратно в отдельной транзакции
`Restore view after auto-dimension`: скрывает категории, возвращает `ViewTemplateId` и
`CropBoxActive`. Геометрия, границы помещений и размеры работают с моделью, а не с VG,
поэтому восстановление состояния вида не влияет на результат.

Сбор не фильтрует по толщине/форме — решение «фасад/не фасад» принимает только
классификатор (шаг 1), не сборщик: тонкие, дуговые, витражные стены все штампуются в grid.

| Источник | В периметр (выделение) | В grid/flood-fill |
|----------|------------------------|-------------------|
| `OST_Walls`, `OST_StructuralColumns`, `OST_StructuralFraming` на виде (в т.ч. скрытые) | по flood-fill | футпринт (axis ± halfWidth / заполненный BBox колонны) |
| `OST_RoomSeparationLines` на виде (в т.ч. скрытые) | только если хотя бы одна проба «снаружи» (типичные внутренние линии — нет) | `LocationCurve`, `halfWidth = 0` → `StampHalfWidth` ≥ 300 мм |

## Шаг 1 — периметр (`PerimeterElementFinder` + `GridFloodFill`)

Grid + flood-fill «снаружи». Периметрная стена отличается тем, что пространство за её
**наружной** гранью соединяется с бесконечным «снаружи»; внутренняя перегородка открывается
в замкнутую комнату — недостижима flood-fill. Корректно для **любой формы здания**
(L/П, балкон, двор) без специальной обработки формы.

1. Любой элемент с `LocationCurve` (прямая, дуга, сплайн) — `Curve.Tessellate()` в отрезки оси; для `Wall` добавляется `wall.Width`. Каркас и линии разделения помещений (`OST_RoomSeparationLines`) — `halfWidth = 0`.
2. Колонны (`FamilyInstance`/`LocationPoint`, без `SuperComponent`) — 4 стороны и заполненное тело их BoundingBox.
3. Bounding box всех футпринтов → целочисленная сетка шага `PerimeterGridCellMm` = **300 мм**, с отступом `MarginMm` = **1000 мм** (граница сетки гарантированно «снаружи»).
4. Отметить занятыми ячейки футпринтов: стены — **дистанция-до-отрезка** (капсула), колонны — заполненный BBox. `halfWidth` стены поднимается минимум до одной ячейки (`StampHalfWidth`), поэтому тонкие/безтолщинные стены тоже герметично запечатывают grid.
5. **BFS flood-fill** с границы сетки по 4-соседям через свободные ячейки → «снаружи». Замкнутые карманы недостижимы → «внутри». Порога по площади нет: «снаружи» — только достижимость от границы сетки.
6. Пробы «снаружи» по обеим сторонам оси
   (`axis(t) ± n × (StampHalfWidth + 0.51 × PerimeterGridCellMm)`) выводят центр пробной ячейки
   за собственный растровый штамп стены. Число проб округляется вниз с малым epsilon, чтобы
   математически целое отношение не теряло пробу из-за двоичной погрешности, и поднимается
   минимум до 10; расчётное значение выше 10 сохраняется. Пробы
   размещаются в центральной части оси с торцевым отступом
   `min(PerimeterGridCellMm, Length / 4)`. Это исключает штампы примыкающих стен у Г-образных
   стыков. Число наружных проб пересчитывается в **полную длину** исходной оси; у хорды короче
   ячейки остаётся одна проба в середине.
7. У стен и кривых длины суммируются **по элементу** отдельно для левой и правой стороны: у хорд
   одной дуги сторона общая. У колонны каждая сторона BBox проверяется отдельно, поскольку стороны
   смотрят в разные направления. Элемент попадает в периметр, если наружу смотрит **одна** сторона
   и проходит единое правило `IsExposedEnough`: для оси короче
   `PerimeterMinFacadeLengthMm` (**500 мм**) — нужна вся длина; для длиннее — ≥500 мм **И**
   ≥`PerimeterFacadeRatio` (**0.5**) доли оси. Долевой порог отсекает внутренний элемент, у
   которого локальная протечка/ниша экспонирует ≥500 мм малой долей длинной оси.
8. Колонны (`FamilyInstance`, `SuperComponent: null`, `LocationPoint`) — это **замкнутый
   прямоугольник их BoundingBox**. Тело штампуется заполненным прямоугольником; для пробы каждой
   стороны `halfWidth` равен половине перпендикулярного размера сечения. План 2D: берётся только
   X,Y, Z игнорируется (может быть неточным у семейств с неродной привязкой). BBox `null`
   (скрытые/повреждённые) → колонна пропускается. Через то же
   `IsExposedEnough`: фасадная/угловая колонна открыта наружу одной-двумя сторонами целиком,
   внутренняя в протечке — лишь частью стороны. Dimension — только `Wall`.

`TopologyBuilder` участвует только как **дополнительное подтверждение**: стена, отклонённая
порогами flood-fill, восстанавливается, если входит в крупнейший внешний topology-контур и имеет
хотя бы одну наружную flood-пробу. Нулевое flood-свидетельство topology самостоятельно не
принимает. Граф строится для любого периметрального прохода, поэтому debug и production используют
одинаковый набор элементов. Основным фильтром остаётся растр: planar-цикл требует замкнутого кольца
осей и при разрывах может выбрать внутреннее кольцо.

После topology применяется узкий fallback для угловых разрывов: оставшиеся прямые стены образуют
endpoint-граф с допуском `ContourVertexMergeMm` = 300 мм. Компонента восстанавливается целиком
только как простая цепочка без циклов и T-ветвлений, если её два свободных торца касаются торцов
двух разных уже выбранных фасадных стен и хотя бы одна стена цепочки имеет наружную flood-пробу.
Контакт с серединой стены и компоненты с нулевым flood-свидетельством не принимаются.

`WallType.Function` не используется.

## Шаг 1b–1c — размеры периметра

После flood-fill: collinear-кластеры → dimension-цепочки по **наружным** граням стен.

| Лог | Класс | Действие |
|-----|-------|----------|
| 1b | `WallCollinearClusterer` | группировка по направлению → по стороне здания (голосование по flood-fill сетке, центроид — fallback) → наружная грань по стороне → сортировка вдоль оси; обрыв сегмента при &#124;Δperp&#124; наружной грани &gt; `PerimeterFacadeToleranceMm` (500 мм) от опорной грани сегмента; разрыв вдоль оси &gt; `PerimeterCollinearGapMm` (200 мм) |
| 1c | `PerimeterDimensionService` | refs — торцевые грани стен (нормаль ∥ линии размера), не боковая фасадная грань; offset `PerimeterOffsetMm` = 1000 мм наружу от габарита сегмента; Info-сводка пропусков |

**Сторона «наружу» (шаг 1c, `ResolveOutwardAxis`).** Критерий — **flood-fill сетка шага 1**
(`PerimeterElementFinder` отдаёт её в `PerimeterFindResult.Grid`), **не** `Wall.Orientation` и **не**
центроид. `GridFloodFill.VoteOutsideSide` пробует обе стороны стены **в тех же точках, по которым
`MeasureOutsideLength` набирал наружную длину для отбора в периметр** (шаг вдоль оси =
`PerimeterGridCellMm`, отступ `ProbeOffset` = `StampHalfWidth` + `0.51 × PerimeterGridCellMm`):
+1 за попадание в «снаружи» по `candidate`, −1 за
противоположную сторону; знак суммы по стенам сегмента — направление offset-а. Совпадение точек
с отбором периметра гарантирует, что у прошедшей отбор стены голос ненулевой (фиксированные доли
`t` этого не давали: короткая стена между примыкающими уходила в fallback).

Центроид (`ComputeBuildingCentroid`) остался **fallback**-ом — когда сетка недоступна или голосов 0.
Он верен только для выпуклого плана: на Г/П-образном плане, в нишах и у выступающих крыльев вектор
«от центроида» смотрит внутрь здания, и цепочка уезжала внутрь. Если и центроидный путь не нашёл
ни одной грани, `ResolveOutwardAxis` возвращает `XYZ.Zero` — сегмент отбрасывается, а не ставится
наугад в непроверенную сторону.

Наружная координата сегмента — `max` по двум оценкам на стену: центр фасадной грани
(`TryGetFacadeFaceByOutwardAxis` — грань по **уже известному** направлению наружу, проба ставится
за внутренней гранью, центроид не участвует) и `ось · outwardAxis + Width/2` как нижняя граница.
Вторая оценка занижена при привязке линии расположения не по центру (Core/Finish Face) и обнуляется
при `Width = 0` (витраж), поэтому **сегмент без единой найденной фасадной грани отбрасывается**
(`facadeFaces == 0`) — иначе положение линии осталось бы на этой грубой оценке.

**Refs (шаг 1c).** Линия размера идёт **вдоль** оси стен сегмента — reference должна быть плоскостью
с нормалью **∥ линии размера** (иначе все проекции refs схлопываются в одну точку и `Dimension`
получается вырожденным). Это торцевые грани каждой стены сегмента, а **не** боковая фасадная грань
(`TryGetOutwardFacadeFace`, нормаль ⟂ оси стены — используется только для позиционирования линии
размера offset-ом наружу). Соседние торцы стыкующихся стен дают почти совпадающие проекции —
дедуп по `EndpointGapMm` (сейчас 50 мм, ponytail; было 200), но **только между разными стенами**: собственные два торца
одной короткой стены (короче 200 мм) от дедупа не страдают (сравнение — по `Wall.Id`).

**Поиск торцевой грани — два пути** (`WallFaceReferenceHelper`):

1. **`TryGetEndCapFaceByRay`** (основной) — `ReferenceIntersector` с фильтром по `Wall.Id`, луч
   от точки за торцом стены (`EndCapRayMarginMm` = 50 мм снаружи) внутрь вдоль оси. Реальное
   пересечение луча с солидом устойчиво к геометрии стыка/митра соседних стен. Требует **любой**
   `View3D` в документе (без шаблона), не обязательно активный, новый не создаётся.
2. **`TryGetClosestParallelFace`** (fallback, если в документе нет `View3D`) — проба чуть **внутрь**
   от торца (`EndCapProbeInsetMm` = 10 мм, не строго в торце: в самой точке дистанция до его же
   грани ≈ 0 и на стыке стен может уйти в минус, тогда выбралась бы дальняя грань).

Кластер с **&lt; 2** стенами — пропуск (лог `singleWallSeg` / `singleWallCluster`).

**Сегментация по стороне здания (шаг 1b).** Одно каноническое направление (напр. `dir=[0,1]`)
объединяет две противоположные стороны здания (восточный/западный фасад) — `TryGetOutwardFacadeFace`
корректно находит наружную грань каждой стены по отдельности, но без разделения по стороне
сортировка вдоль оси перемежает стены разных фасадов и рвёт сегмент почти на каждой паре
(было: 15 сегментов по 2–4 стены вместо одной цепочки на фасад). Порядок внутри цикла важен:
**сторона определяется первой** (`ResolveWallSide` — голосование по сетке, тот же
`GridFloodFill.VoteOutsideSide`, что и на шаге 1c), и уже по ней берётся наружная грань
(`TryGetFacadeFaceByOutwardAxis`). Обратный порядок (грань по центроиду → сторона по грани) на
невыпуклом плане брал у стены возле реентрант-угла **внутреннюю** грань: её `FaceOutwardCoord`
выпадал из ряда своей же стороны и `facadeBreak` рвал прямой фасад на одиночные сегменты.
Fallback при 0 голосов — знак `середина оси · perpAxis` относительно центроида (не грани: её
выбор сам зависит от стороны — циклическая зависимость). Внутри каждой стороны — прежняя логика
сортировки вдоль оси и обрыва по `PerimeterFacadeToleranceMm`/`PerimeterCollinearGapMm`.

**Сегментация фасада внутри стороны (шаг 1b).** Стены одной стороны сортируются вдоль оси.
`FaceOutwardCoord` каждой стены — проекция её грани на **outwardAxis той же стороны** (`perpAxis`
для `positiveSide`, `perpAxis.Negate()` для `negativeSide`), не на канонический `perpAxis`
направления: иначе «дальше наружу» на отрицательной стороне означало бы **меньшее** значение, и
`Math.Max` в `refOutward` находил бы ближайшую к центроиду грань вместо самой дальней. `refOutward`
— координата **самой наружной** грани текущего сегмента (max `FaceOutwardCoord`, теперь корректно
для обеих сторон). Стена включается в сегмент, пока &#124;`faceOutward` − `refOutward`&#124; ≤ **500 мм**;
при превышении сегмент закрывается (если ≥ 2 стен) и начинается новый от грани текущей стены.
Dimension-линия ставится на **1000 мм** наружу от max наружной грани **сегмента** (пересчитано
отдельно в `PerimeterDimensionService.TryBuildChain`), не всего направления.

### Карта пропусков периметра

Элемент может быть **выделен** (`Selection.SetElementIds`), но **не получить** dimension-цепочку:

| Этап | Условие | Info-счётчик |
|------|---------|--------------|
| `WallCollinearClusterer` | Не `Wall` | `notWall` |
| `WallCollinearClusterer` | `Curve is not Line` (дуга/сплайн) | `notLinear` |
| `WallCollinearClusterer` | `TryGetOutwardFacadeFace` → false | `noFace` |
| `WallCollinearClusterer` | Сегмент из 1 стены после обрыва | `singleWallSeg` |
| `PerimeterDimensionService` | `walls.Count < 2` | `singleWallCluster` |
| `PerimeterDimensionService` | `refs < 2`, либо направление наружу не определено (сетка 0 голосов и граней нет), либо ни одной фасадной грани в сегменте | `refs<2` |
| `DimensionChainWriter` | `NewDimension` exception | `API` |

## Шаг 2 — размеры в помещениях

**Шаг 1.5 — фильтр Room Bounding стен (`RoomBoundingFilter`).** До просчёта границ помещений
отдельная транзакция-Commit меняет `WALL_ATTR_ROOM_BOUNDING` по толщине: стены **тоньше**
`RoomBoundingWallMinWidthMm` (50 мм) — Room Bounding **выкл**, **толще или равно** порогу — **вкл**.
**Витражи** (`WallType.Kind == WallKind.Curtain`) не трогаются — не фильтруются и не включаются.
Один проход по уже собранным на шаге 0 элементам (`collected`) без второго `FilteredElementCollector`;
меняет только стены, чьё значение отличается (без лишних грязных элементов). `Commit` до
`RoomBoundaryCollector.Collect` → `room.GetBoundarySegments` (шаг 2b) видит обновлённые границы.
**Меняет модель пользователя** — Room Bounding остаётся в сохранённом документе. Применяется только
при `CreateRoomDimensions`; периметр (шаг 1) не затрагивает.

Помещения: `RoomBoundaryCollector.GetRoomsOnLevel(view)` — doc-wide по `GenLevel`, не view-scoped;
Далее: finish-контур → **единственный merge** (300 мм, per room, линия ближе к interior) → смещение **300 мм** внутрь → `NewDimension` (или отладочные `DetailLine`).

| Лог | Класс | Действие |
|-----|-------|----------|
| 2a | `RoomBoundaryCollector.GetRoomsOnLevel` | подсчёт помещений на `view.GenLevel` |
| 2b | `RoomBoundaryCollector.Collect` | IFC-контур (`ExporterIFCUtils`) + тесселляция + `RoomLineMerger.MergeFinishBoundaries` (300 мм, per room) → отбрасывание merge-сегментов &lt; `MinMergedBoundaryMm` (50 мм) |
| 2c | `RoomOffsetLineBuilder` | `ResolveRoomSideNormal` → offset `RoomOffsetMm` внутрь → группировка по (комната, каноническое направление, полоса `FinishBoundaryMergeMm`) в одну цепочку на сторону |
| 2d | `RoomDimensionService` (`CreateChains` / `DrawDebugLines`) | production: `EvaluateChain` + `NewDimension`; отладка: `DetailLine` в месте размерной линии (та же геометрия `TryBuildDimensionLine`) |

**Refs (шаг 2d).** Только `AddPerpendicularWallReferences` — стены ⟂ направлению цепочки, их
фасадная грань (`TryGetInteriorFacadeFace`) имеет нормаль **∥** направлению цепочки. Прежний
`AddParallelWallReferences` (стены ∥ направлению цепочки, их боковая грань ⟂ ей) удалён — такая
грань не даёт корректной проекции на линию размера и портила всю цепочку. `IsPerpendicular` —
угловой допуск 5° (`VectorHelper.IsPerpendicular(a, b)`, симметричный с `IsParallel`), а не старый
точный допуск `1e-6`.

**Группировка offset-цепочек (шаг 2c).** Один merge-сегмент finish (напр. стена, разорванная
дверным проёмом) раньше давал отдельную короткую offset-цепочку на каждый разрыв. Теперь все
цепочки одной комнаты с параллельным направлением и `MergedPerpOffset` в пределах
`FinishBoundaryMergeMm` (300 мм) объединяются в одну (along-диапазон расширяется, сегменты и refs
собираются вместе) — одна цепочка на сторону помещения вместо N.

### Inward-нормаль стороны помещения (`GeometryHelper.ResolveRoomSideNormal`)

Каскад из трёх уровней, каждый — попытка определить, какая сторона finish-сегмента смотрит внутрь помещения:

1. **Winding по полигону** (`TryResolveInwardNormalByWinding`) — ищет ближайшее параллельное ребро среди **всех** зарегистрированных контуров помещения (внешний + внутренние «дыры» — колонны), берёт `left-normal` этого ребра. Основной путь, покрывает почти все сегменты.
2. **Проба ±150 мм** (`RoomPolygonProbeMm`, `TryResolveInwardNormalByPolygonProbe`) — если ни одно ребро не подошло (`bestEdge < 0`), однократная `IsPointInsidePolygon` в обе стороны от mid.
3. **`GetRoomAtPoint`-лестница** (`RoomInteriorStepMm` × 1/2/3 = 50/100/150 мм, `TryResolveInwardNormalByRoomProbes`) — последний fallback, если полигон не дал однозначного ответа вообще.

**Полигон-с-дырами.** `RegisterRoomPolygon` регистрирует **все** contour-loops из `ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray` (не только внешний по площади): внешний нормализуется в CCW, внутренние («дыры» — свободностоящие колонны в помещении дают отдельный inner loop, а не выемку во внешнем) — в CW. Тогда interior помещения остаётся **слева от обхода любого контура**, и `IsPointInsidePolygon(point, loops)` — чётность по XOR результатов на каждом loop (эквивалентно ray-casting по объединённым рёбрам, ориентация роли не играет). До этого фикса регистрировался только внешний loop — сегменты вокруг колонн не находили ребра (`polygonMiss`) и уходили в шаткий `GetRoomAtPoint`-fallback без перепроверки.

Ориентация (внешний CCW / дыры CW) — общий приватный `NormalizeLoopsAsPolygonWithHoles`, используется и `RegisterRoomPolygon` (contour-loops из IFC), и fallback-путём `TryBuildRoomBoundaryLoops` (`room.GetBoundarySegments`, когда `RegisterRoomPolygon` не вызывался) — одна реализация, а не две независимые копии.

**Отладка размещения цепочек.** `PlanDimensionOptions.UseDebugLines = true`:

- **периметр** — штатно один замкнутый красный контур
  (`PerimeterContourBuilder` → `PerimeterDimensionService.DrawDebugLines`, цвет `(255,0,0)`):
  внешний planar-контур по тесселированным осям всех прямых и криволинейных стен → фасадный контур
  **без debug-offset**. Для каждой хорды кривой стены используется локальная наружная нормаль и
  смещение `Width/2`. Если фасадная геометрия Revit недоступна, используется `axis ± Width/2`; если
  фасадный contour всё равно невалиден — замкнутый осевой contour. Production-шаг 1c
  (`CreateChains` / `NewDimension`) от debug-контура не зависит. Если замкнутый contour не построен,
  debug-режим рисует независимые наружные dimension-линии из production-расчёта как последний fallback.
- **комнаты** — `RoomDimensionService.DrawDebugLines`, цвет по помещению через HSV-палитру
  (`PlanDebugLineHelper.GetRoomColor`): hue по золотому углу 137.5° на полном круге (радужное
  различие соседних комнат), отворот от красной зоны 0°±22° (зарезервирована за периметром),
  лёгкая модуляция saturation/value по золотой пропорции → цвета различимы при десятках помещений.
- room-debug рисует **все** цепочки с вычисленной геометрией, включая отброшенные по `refs<2`, и
  логирует диагноз `Диагноз #N: refs=… (ok=…, notFace=…, disjoint=…)`.
- `TryBuildDimensionLine` общий для room debug и production → debug-линии комнат отражают реальную геометрию.

Production: `PlanDimensionOptions.Production` — `NewDimension` вместо `DetailLine` (комнаты; периметр — цепочки, не контур).
Текущий выбор — в `AutoDimensiondHandler` (`Default` = debug включён).

**Логирование.** Шаги 0–1c (периметр + размеры), 2a–2d (помещения).
Debug-контур периметра (`PerimeterContourBuilder`):

1. `PerimeterElementFinder` передаёт в topology **все тесселированные сегменты всех стен**
   активного плана и сохраняет результат в `PerimeterFindResult`. Flood-проба хранится как
   `IsPerimeterCandidate`: это evidence для выбора дубликатов и диагностики,
   а не фильтр входной геометрии. Благодаря этому стены, уходящие внутрь здания, остаются в графе и дают
   реальные T/L/X-контакты с оболочкой.
2. `PlanarGraphBuilder` выполняет planar noding: режет оси в пересечениях X/T/L и коллинеарных
   перекрытиях, допускает малое продолжение только у торца для реального контакта и дедуплицирует
   атомарные рёбра. Близкие параллельные стены **не** объединяются по одному лишь расстоянию.
3. Перед обходом граней `TopologyFaceFinder` добавляет только безопасные коллинеарные мосты через
   разрыв до `ContourGapBridgeMm`: мост не должен пересекать граф, а grid-пробы должны подтверждать
   наружную сторону. Затем итеративно удаляются degree-1 ветви и graph bridges (Tarjan), поэтому
   внутренние стены и соединённый перемычкой внутренний цикл не попадают в оболочку.
4. Half-edge обход перечисляет грани планарного графа. Главная наружная грань выбирается
   детерминированно сначала по абсолютной площади, затем по длине рёбер-кандидатов и `SourceId`;
   отрицательная ориентация
   соответствует неограниченной стороне главной циклической компоненты. Grid Outside фиксирует
   расхождения в диагностике, но не отклоняет валидный геометрический контур.
5. `PerimeterContourBuilder` переиспользует уже построенный topology-контур и преобразует его в
   наружные фасадные линии без дополнительного debug-смещения. Прямые стены используют реальную
   Revit-грань либо `axis ± Width/2`; каждая хорда кривой стены смещается локально на `Width/2`.
   При невалидном фасадном результате используется замкнутый осевой contour.
6. Итоговый лог содержит `geometry=Facade|Axis|None`, planar-узлы, контакты, удалённые ветви,
   graph bridges, число граней, cyclic components, grid disagreements и facade-axis fallbacks.
   При отсутствии контура отдельно рисуются доступные production dimension-линии.

Детали алгоритма и границы модулей: [`Docs/superpowers/specs/2026-07-31-perimeter-planar-exterior-contour-design.md`](superpowers/specs/2026-07-31-perimeter-planar-exterior-contour-design.md).
Автоматический test project topology удалён как неактуальный; обязательная проверка — сборка R23
и ручная Revit-приёмка. Production-путь `PerimeterDimensionService.CreateChains` не использует
debug contour builder, но получает тот же topology-подтверждённый набор стен.

**Merge** (`RoomLineMerger` → `ParallelLineMerger.MergeTowardRoomSide` + `ResolveInnermostPerpOffset`):

| Место | Порог Δperp / gap | Сторона объединённой линии |
|-------|-------------------|----------------------------|
| Finish-границы (`RoomBoundaryCollector`, per room) — **реализовано** | ≤ 300 мм | finish-линия **ближе к interior**; затем offset |
| Offset-цепочки (после удлинения, cross-room) — **запланировано** | ~1000 мм | ближе к interior; см. backlog P1 |

**Противоположные стороны не сливаются** — инвариант живёт в `ParallelLineMerger.CanMerge`
(`left.Perpendicular · right.Perpendicular > 0`), а не в предикатах вызывающих сервисов.
`Perpendicular` ориентирован по hint (inward для комнат, outward для фасада), поэтому у двух
противолежащих сторон он противонаправлен, и `PerpOffset` у них измерен в разных системах:
для сторон на координатах `a` и `b` разность равна `|a + b|`, а не расстоянию между ними. Без
проверки знака стороны, почти симметричные относительно нуля координат, сливались независимо
от реального расстояния (комната 807: стены в 2325 мм дали `|Δ| ≈ 175 мм` → одна линия грани
терялась).

**Ограничения v1:** периметр и помещения — refs только с `Wall`; `OST_RoomSeparationLines` — в геометрии линии, без `Reference`.
Повторный запуск создаёт дубликаты размеров.

## Ограничения

- Периметр собирается по активному виду (`view.Id`), помещения — по документу с фильтром по `view.GenLevel`.
- `OST_RoomSeparationLines` участвуют в grid (как `LocationCurve`, `halfWidth = 0`); в выделение попадают только линии с пробой «снаружи». Элементы из связей не собираются.
- Кривые стены тесселируются и участвуют в topology-контуре и debug-фасаде; production dimension
  по ним по-прежнему создаёт цепочки только для прямых `Line` (дуги пока пропуск).
- **Стена, обе стороны которой смотрят в замкнутое пространство, периметром не считается** — следствие flood-fill инварианта (лоджия/атриум/двор, запечатанный витражом).
- Незамкнутая модель (разрыв в наружном контуре шире `PerimeterGridCellMm`) даёт протечку flood-fill внутрь: в периметр попадёт много внутренних стен. Признак в логе — `elements` сопоставимо с общим числом стен вида.
- `PerimeterGridCellMm` = 300 мм; на планах >100 м может понадобиться адаптивный шаг. Минимальная полу-толщина штампа в одну ячейку сохраняет герметичность диагональных стен при 4-связном BFS.

## Известные дефекты

Ранние баги растеризации (раздутие диагональных стен, потеря тонких/дуговых стен), определения нормали (инверсия на winding-обходе, дыры-колонны в полигоне), слияния противолежащих сторон помещения в `CanMerge` и знака outward периметра (центроид → flood-fill сетка) — исправлены. История — в git.

Открытые:

| Дефект | Причина | Симптом |
|--------|---------|---------|
| Нестабильный origin сетки | Начало зависит от bbox модели, шаг жёсткий | Щель между блоками запечатывается непредсказуемо |
| Проёмы не штампуются | Дверь/окно — не занятая ячейка | Дыра в оболочке, заливка может утечь |
| Дубли цепочек в одном помещении | Кандидат на каждый граничный сегмент; противоположные `Perpendicular` не merge | 2+ линии на одно направление, одинаковый пролёт |
| Cross-room merge не срабатывает | `CanMerge` требует сонаправленный `Perpendicular`; у соседних комнат через перегородку нормали противоположны | Коридорные цепочки не объединяются |
| Кривые стены без refs | `RoomDimensionService` принимает только `LocationCurve` + `Line` | Дуги/сплайны в контуре — пропуск refs |
| Линии разделения без refs | `OST_RoomSeparationLines` не дают `Reference` для `NewDimension` | Цепочки через такие границы — `refs<2` |
| **Locality: линия ↔ грань (room)** | `MergedPerpOffset` усредняется мерджером по сегментам разных комнат, а грани стоят на реальных позициях → для «чужих» комнат линия не пересекает их грани | Остаточный `disjoint` в многореференсных cross-room цепочках (`Диагноз #N`: `ok` лишь у части refs). Фикс — привязать `MergedPerpOffset` к выбранной грани (арх. обзор #1). Production частично терпит: `ok≥2` → размер ставится. |

**Направление решения (периметр):** заменить булеву «снаружи» разметкой регионов
(двор/шахта/комната/улица — по достижимости и накрытию кровлей), чтобы вернуть стены
лоджий/дворов без порога по площади.

## Запланированные исправления (размеры периметра)

**Реализовано (P0):** Info-сводка пропусков; сегментация фасада по `PerimeterFacadeToleranceMm` (500 мм); разделение по стороне здания до сортировки вдоль оси; refs — торцевые грани стен (`TryGetEndCapFaceByRay` + fallback `TryGetClosestParallelFace`); удаление вырожденных `Dimension`.

| Приор. | Задача | Где | Суть |
|--------|--------|-----|------|
| ✅ P0 | Debug-контур периметра | `PerimeterContourBuilder` + `DrawDebugLines` | один красный замкнутый planar-контур: фасад без offset; fallback — наружная линия `axis ± Width/2`, затем замкнутый осевой contour |
| P1 | Криволинейные стены | `WallCollinearClusterer` + `TryBuildChain` | refs для дуговых участков периметра |
| P2 | Колонны на периметре | `PerimeterDimensionService` | endpoint refs или явный пропуск с логом |

### Порядок проверки (периметр)

1. План со **ступенчатым фасадом** (отступ 400 мм / 600 мм / 900 мм) — цепочка не должна объединять
   участки с Δperp > 500 мм; на 400 мм — в одном сегменте.
2. План с **балконом** (выступ) — аналогично.
3. Лог: `Шаг 1b: … сегментов` + `Шаг 1c итог: created/total` + `Шаг 1c пропуски: …`.
4. Сравнить count выделенных элементов vs refs в цепочках — расхождение объясняется таблицей «Карта пропусков».
5. Regression: прямоугольный контур — одна цепочка на сторону, без лишних обрывов.
6. **Debug-контур:** один красный замкнутый контур; в логе `Шаг 1c debug: красный контур` с
   `граней≥1`, `cyclicComponents≥1`, `geometry=Facade|Axis` и `нарисовано>0`.
   Для сложной формы проверить `ветвейУдалено`, `graphBridges` и `gridРасхождений`. При
   `geometry=None` — Warning и отдельная строка fallback с `нарисовано>0`, если production-расчёт
   дал независимые наружные линии.

## Запланированные исправления (размеры в помещениях)

> Сверка с [Building Coder — Dimension Walls by Iterating Faces](https://jeremytammik.github.io/tbc/a/0539_dim_walls_it_face.htm). Геометрию проверять через `UseDebugLines`.

**Реализовано (P0):** refs — только перпендикулярные стены (`AddPerpendicularWallReferences`, допуск 5°); одна цепочка на сторону комнаты (`GroupByRoomDirectionOffset`, 300 мм); **padding размерной линии** по along = `EndpointGapMm` — иначе грани крайних стен (в зоне gap фильтра) оказывались за пределами bounded-линии (`Face.Intersect == Disjoint`, массовый пропуск).

| Приор. | Задача | Где | Суть |
|--------|--------|-----|------|
| P1 | **Locality: линия ↔ грань** | `RoomOffsetLineBuilder` / `RoomDimensionService` | Привязать `MergedPerpOffset` к координате выбранной interior-грани вместо усреднения — корень остаточного `disjoint` в cross-room цепочках (арх. обзор #1) |
| P1 | Повторный merge offset-цепочек | `RoomLineMerger` (новый pass) | Cross-room merge коллинеарных цепочек (~1000 мм). `OffsetLineMergeMm` зарезервирован. **Недостаточно снять предикат по `Room.Id`:** у соседних комнат через перегородку `Perpendicular` противонаправлен, и `CanMerge` отсечёт пару — cross-room pass должен приводить смещения к общей системе отсчёта, а не сравнивать `PerpOffset` из разных |
| P1 | Дуговые / криволинейные стены | `RoomDimensionService` (refs) | IFC-контур тесселирует дуги; для refs — грань по геометрии или `FindReferencesByDirection` |
| P1 | Линии разделения помещений | `CollectReferences` | `DetailCurve` + endpoint refs, либо `SpatialElementGeometryCalculator`, либо пропуск с `Info`-логом |
| P2 | `FindReferencesByDirection` | `CollectReferences` | Луч по offset-линии перпендикулярно цепочке → стабильные refs |
| P2 | Удалить дубликаты при повторном запуске | `PlanDimensionCoordinator` | Фильтр/маркер предыдущих auto-dimension перед созданием |

### Порядок проверки (помещения)

1. Запустить команду на плане с помещениями; убедиться, что отладочные линии стоят **внутри** комнат на отступе 300 мм от finish.
2. Лог: `Шаг 2b: … merge N → M` — если `M` ≈ 4× число комнат, сработал дефект дублей (P0).
3. Лог: `refs<2` в `Пропуск:` — смотреть `Wall … face не найдена` (P0/P1).
4. Исправить P0 → снова `PlanDimensionOptions.Default`, сверить refs в логе (`refs≥2` на каждую линию).
5. `PlanDimensionOptions.Production` в handler → проверить `NewDimension` на том же плане.

### Ссылки на примеры Revit API

| Источник | Что взять |
|----------|-----------|
| [Building Coder — Dim Walls Iterate Faces](https://jeremytammik.github.io/tbc/a/0539_dim_walls_it_face.htm) | `GetClosestFace`, `ComputeReferences = true`, `NewDimension(view, line, refs)` |
| [Autodesk Forums — NewDimension ReferenceArray](https://forums.autodesk.com/t5/revit-api-forum/newdimension-referencearray/td-p/9609422) | refs с `PlanarFace` ∥ оси стены, линия размера перпендикулярна граням |
| [Autodesk Forums — inner faces from room boundary](https://forums.autodesk.com/t5/revit-api-forum/how-to-get-inner-faces-from-every-wall/td-p/7954802) | `GetBoundarySegments` + `GetSideFaces(Interior)` + проверка нормали к `LocationPoint` комнаты |

## Отвергнутые альтернативы (поиск периметра)

Convex/concave hull, Alpha Shapes и их гибриды, outermost-overlap, ray-escape,
`WallType.Function`, `EnergyAnalysisDetailModel`, Room/Space boundaries как основной источник,
`BooleanOperationsUtils` и морфогенный градиент отвергнуты как основной алгоритм. Alpha Shapes
требует выбора масштаба α и равномерного point sampling, теряет provenance `Wall.Id` и не устраняет
загрязнение точек внутренними стенами.

**Planar graph как основной источник отбора — тоже отвергнут.** Цикл требует замкнутого кольца
осей: у криволинейного фасада с проёмами коллинеарный мост не проходит, `PruneDegreeOneEdges`
выедает открытую цепочку до первого T-стыка с внутренней стеной, и по `max |Area|` выигрывает
внутреннее кольцо. Основной отбор ведёт flood-fill (растр не зависит от формы плана и не требует
замкнутости); planar graph может восстановить только внешнее ребро с ненулевой наружной пробой.

## Диагностика

- Пропуски на виде → скрытые стены в логе `PlanViewElementCollector`, crop box отключён.
- Ложные interior/exterior → `MarginMm`/`PerimeterGridCellMm` или «Известные дефекты» выше.
- `Perimeter ids`: `selected` — итоговые элементы; `topologyConfirmed` — восстановленные внешним topology-контуром при ненулевой flood-пробе; `cornerChainConfirmed` — восстановленные безопасной угловой цепочкой; `topologyMissing` — рёбра внешнего цикла без достаточного подтверждения.
- `Perimeter rejected ids`: ElementId, отклонённые по абсолютному порогу, доле или правилу колонн.
- `Шаг 2a: помещений=0` → помещения не на `view.GenLevel`, либо неразмещены/Not Enclosed (`Area == 0`).
- Некорректные/лишние линии → «Запланированные исправления», чеклист; лог `Цепочка #i: refs=…`.
- `refs<2` в `Пропуск:` → P0: выбор грани; P1: кривые стены / линии разделения.

## Константы

Все пороги merge и отступы (мм) — **`PlanDimensionThresholds.cs`** (`AutoDimensionModule/Core/`). Редактировать вручную перед сборкой.

| Константа | Значение | Назначение |
|-----------|----------|------------|
| `FinishBoundaryMergeMm` | 300 | merge finish-границ и отладочных линий (Δperp + gap) |
| `PerimeterCollinearGapMm` | 200 | разрыв вдоль оси между стенами одного направления |
| `PerimeterGridCellMm` | 300 | шаг flood-fill для классификации наружного периметра |
| `PerimeterMinFacadeLengthMm` | 500 | min длина одной стороны элемента, смотрящей наружу, для попадания в периметр (оси короче — целиком) |
| `PerimeterFacadeRatio` | 0.5 | min ДОЛЯ оси (для осей длиннее 500 мм), открытая наружу; отсекает внутренние элементы у протечек |
| `PerimeterFacadeToleranceMm` | 500 | max &#124;Δperp&#124; наружных граней в одном сегменте периметра |
| `PerimeterOffsetMm` | 1000 | отступ только production dimension-цепочки периметра наружу от фасадных граней; debug-контур не смещается |
| `OffsetLineMergeMm` | 500 | зарезервировано: повторный merge offset-цепочек (план ~1000 мм, см. backlog) |
| `RoomOffsetMm` | 50 | отступ dimension-/отладочной линии от finish (ponytail: временно 50, было 300) |
| `MinBoundarySegmentMm` | 100 | отладка: мин. длина сегмента для отрисовки |
| `MinMergedBoundaryMm` | 50 | после merge finish-границ: мин. длина сегмента до offset |
| `EndCapRayMarginMm` | 50 | отступ начала луча снаружи торца стены (`TryGetEndCapFaceByRay`, `ReferenceIntersector`) |
| `EndCapProbeInsetMm` | 10 | отступ пробы внутрь от торца стены (fallback `TryGetClosestParallelFace` без `View3D`) |
| `ElementMatchToleranceMm` | 300 | сопоставление IFC и BoundarySegment |
| `RoomBoundingWallMinWidthMm` | 50 | порог Room Bounding стен: &lt; — выкл, &gt;= — вкл; витражи не трогаются (`RoomBoundingFilter`, шаг 1.5) |
| `EndpointGapMm` | 50 | стыковка refs на концах цепочки (ponytail: временно 50, было 200; общая для room + production-периметр) |
| `ContourVertexMergeMm` | 300 | максимум малого продолжения торца до реального T/L-контакта; не является глобальным distance snap и не зависит от `EndpointGapMm` |
| `ContourGapBridgeMm` | 1500 | безопасный мост через проём в кольце debug-контура; только коллинеарные тупики без пересечений, с подтверждённой grid-пробами наружной стороной |
| `RoomInteriorStepMm` | 50 | база лестницы GetRoomAtPoint: ×1, ×2, ×3 → 50 / 100 / 150 мм |
| `RoomPolygonProbeMm` | 150 | единственная проба `IsPointInsidePolygon` от finish |
| `RoomSideProbeMm` | 150 | (= `RoomInteriorStepMm × 3`) max шаг GetRoomAtPoint |

Прочие константы (сетка периметра, палитра цветов):

| Константа | Значение | Где |
|-----------|----------|-----|
| `PerimeterGridCellMm` | 300 мм | шаг сетки (`PerimeterElementFinder`) |
| `MarginMm` | 1000 мм | отступ bbox (`GridFloodFill.Build`) |
| `UseDebugLines` | `true` (default) | debug: периметр — красный замкнутый контур; комнаты — HSV `DetailLine`; `false` → `CreateChains` (`NewDimension`). Выбор в `AutoDimensiondHandler` (`Default`/`Production`) |
| `CreatePerimeterDimensions` | `true` (default) | `PlanDimensionOptions`; шаг 1c |
| `CreateRoomDimensions` | `true` (default) | `PlanDimensionOptions`; шаг 2 (debug или production) |
| `DebugLineWeight` | 5 | вес отладочных линий (1–16) |
| `RoomPalette` | HSV-генерация | цвет по индексу помещения (`PlanDebugLineHelper.GetRoomColor`): золотой угол 137.5° на полном круге + отворот от красной зоны 0°±22° (периметр) + модуляция sat/val → различимы при десятках комнат |

## Логи

`Logs/DIM/{DocumentName} DIM.log` (`LogManager.Initialize(revitFileName, "DIM")` в `AutoDimensiondHandler`)

## Исходники

- [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md)
- [`AutoDimensionModule/Services/PerimeterElementFinder.cs`](../AutoDimensionModule/Services/PerimeterElementFinder.cs)
- [`AutoDimensionModule/Services/WallCollinearClusterer.cs`](../AutoDimensionModule/Services/WallCollinearClusterer.cs)
- [`AutoDimensionModule/Models/PerimeterDimensionModels.cs`](../AutoDimensionModule/Models/PerimeterDimensionModels.cs)
- [`AutoDimensionModule/Services/PerimeterDimensionService.cs`](../AutoDimensionModule/Services/PerimeterDimensionService.cs)
- [`AutoDimensionModule/Services/PerimeterContourBuilder.cs`](../AutoDimensionModule/Services/PerimeterContourBuilder.cs) — Revit-adapter: готовая topology → локально смещённые прямые/кривые хорды → axis fallback
- [`GeometryUtils/PlanarGraphBuilder.cs`](../GeometryUtils/PlanarGraphBuilder.cs) — planar noding пересечений и контактных продолжений
- [`GeometryUtils/TopologyFaceFinder.cs`](../GeometryUtils/TopologyFaceFinder.cs) — prune, graph bridges и выбор внешней half-edge грани
- [`GeometryUtils/TopologyBuilder.cs`](../GeometryUtils/TopologyBuilder.cs) — orchestration чистой 2D-топологии
- [`GeometryUtils/PlanarContourBuilder.cs`](../GeometryUtils/PlanarContourBuilder.cs) — чистые merge, corners и validation фасадного/осевого контура
- [`RevitUtils/Helpers/GridFloodFill.cs`](../RevitUtils/Helpers/GridFloodFill.cs)
- [`AutoDimensionModule/Services/PlanViewElementCollector.cs`](../AutoDimensionModule/Services/PlanViewElementCollector.cs)
- [`AutoDimensionModule/Services/RoomBoundaryCollector.cs`](../AutoDimensionModule/Services/RoomBoundaryCollector.cs)
- [`AutoDimensionModule/Services/RoomOffsetLineBuilder.cs`](../AutoDimensionModule/Services/RoomOffsetLineBuilder.cs)
- [`RevitUtils/Helpers/GeometryHelper.cs`](../RevitUtils/Helpers/GeometryHelper.cs) — `ResolveRoomSideNormal`, `RegisterRoomPolygon` (polygon-with-holes)
- [`RevitUtils/Helpers/WallFaceReferenceHelper.cs`](../RevitUtils/Helpers/WallFaceReferenceHelper.cs) — GetClosestFace (Building Coder)
- [`RevitUtils/Helpers/ParallelLineMerger.cs`](../RevitUtils/Helpers/ParallelLineMerger.cs)
- [`AutoDimensionModule/Services/DimensionChainWriter.cs`](../AutoDimensionModule/Services/DimensionChainWriter.cs)
- [`RevitUtils/Helpers/PlanDebugLineHelper.cs`](../RevitUtils/Helpers/PlanDebugLineHelper.cs) — `DrawDebugLines`-механика: `TryDraw`, `GetRoomColor` (HSV-палитра), проекция на плоскость вида
- [`AutoDimensionModule/Services/RoomDimensionService.cs`](../AutoDimensionModule/Services/RoomDimensionService.cs)

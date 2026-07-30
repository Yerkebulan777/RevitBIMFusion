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
  R[GetRoomsOnLevel] --> F[Collect + RoomLineMerger]
  F --> G[RoomOffsetLineBuilder]
  G --> H{UseDebugLines?}
  H -->|да| I[PlanDebugGeometryService]
  H -->|нет| J[RoomDimensionService]
```

`PerimeterElementFinder` использует модульный `GridFloodFill` (сетка занятости + BFS «снаружи»).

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
| `OST_Walls`, `OST_StructuralColumns`, `OST_StructuralFraming` на виде (в т.ч. скрытые) | да, после фильтра flood-fill | футпринт (axis ± halfWidth / точка ± 150 мм) |
| `OST_RoomSeparationLines` на виде (в т.ч. скрытые) | только если хотя бы одна проба «снаружи» (типичные внутренние линии — нет) | `LocationCurve`, `halfWidth = 0` → `StampHalfWidth` ≥ 150 мм |

## Шаг 1 — периметр (`PerimeterElementFinder` + `GridFloodFill`)

Grid + flood-fill «снаружи». Периметрная стена отличается тем, что пространство за её
**наружной** гранью соединяется с бесконечным «снаружи»; внутренняя перегородка открывается
в замкнутую комнату — недостижима flood-fill. Корректно для **любой формы здания**
(L/П, балкон, двор) без специальной обработки формы.

1. Любой элемент с `LocationCurve` (прямая, дуга, сплайн) — `Curve.Tessellate()` в отрезки оси; для `Wall` добавляется `wall.Width`. Каркас и линии разделения помещений (`OST_RoomSeparationLines`) — `halfWidth = 0`.
2. Колонны (`FamilyInstance`/`LocationPoint`, без `SuperComponent`) — `LocationPoint` + фиксированный радиус `ColumnHalfWidthMm` = **150 мм** (≈ типичная колонна 250 мм + запас на grid 150 мм).
3. Bounding box всех футпринтов → целочисленная сетка шага `GridMm` = **300 мм**, с отступом `MarginMm` = **1000 мм** (граница сетки гарантированно «снаружи»).
4. Отметить занятыми ячейки футпринтов: **дистанция-до-отрезка** (капсула), не axis-aligned bbox — иначе диагональная стена раздувается до ×√2. `halfWidth` поднимается минимум до половины ячейки (`StampHalfWidth`), поэтому тонкие/безтолщинные стены тоже запечатывают grid.
5. **BFS flood-fill** с границы сетки по 4-соседям через свободные ячейки → «снаружи». Замкнутые карманы недостижимы → «внутри». Порога по площади нет: «снаружи» — только достижимость от границы сетки.
6. Стена = периметр iff **хотя бы одна** проба «снаружи». Пробы по всей длине оси с шагом в ячейку: `axis(t) ± n × (StampHalfWidth + GridMm)`, нормаль к оси (не `Wall.Orientation`).
7. Колонны/фрейминг/линии разделения: периметр если проба от точки/оси попадает в «снаружи». Линии разделения внутри контура здания обе стороны «внутри» → не выделяются; дополнительно запечатывают grid между комнатами. Dimension — только `Wall`.

`WallType.Function` не используется.

## Шаг 1b–1c — размеры периметра

После flood-fill: collinear-кластеры → dimension-цепочки по **наружным** граням стен.

| Лог | Класс | Действие |
|-----|-------|----------|
| 1b | `WallCollinearClusterer` | группировка по направлению → по стороне здания (знак координаты наружной грани относительно центроида) → сортировка вдоль оси; обрыв сегмента при &#124;Δperp&#124; наружной грани &gt; `PerimeterFacadeToleranceMm` (500 мм) от опорной грани сегмента; разрыв вдоль оси &gt; `PerimeterCollinearGapMm` (200 мм) |
| 1c | `PerimeterDimensionService` | refs — торцевые грани стен (нормаль ∥ линии размера), не боковая фасадная грань; offset `PerimeterOffsetMm` = 1000 мм наружу (по `TryGetOutwardFacadeFace`); Info-сводка пропусков |

Знак «наружу» — центроид собранных элементов (`PerimeterDimensionService.ComputeBuildingCentroid`), **не** `Wall.Orientation`.

**Refs (шаг 1c).** Линия размера идёт **вдоль** оси стен сегмента — reference должна быть плоскостью
с нормалью **∥ линии размера** (иначе все проекции refs схлопываются в одну точку и `Dimension`
получается вырожденным). Это торцевые грани каждой стены сегмента, а **не** боковая фасадная грань
(`TryGetOutwardFacadeFace`, нормаль ⟂ оси стены — используется только для позиционирования линии
размера offset-ом наружу). Соседние торцы стыкующихся стен дают почти совпадающие проекции —
дедуп по `EndpointGapMm` (200 мм), но **только между разными стенами**: собственные два торца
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
(было: 15 сегментов по 2–4 стены вместо одной цепочки на фасад). Стены сначала делятся на
`positiveSide`/`negativeSide` по знаку `faceCenter · perpAxis` относительно центроида, затем
внутри каждой стороны — прежняя логика сортировки и обрыва.

**Сегментация фасада внутри стороны (шаг 1b).** Стены одной стороны сортируются вдоль оси.
`refOutward` — координата **самой наружной** грани текущего сегмента (max `faceCenter · outwardAxis`).
Стена включается в сегмент, пока &#124;`faceOutward` − `refOutward`&#124; ≤ **500 мм**; при превышении сегмент
закрывается (если ≥ 2 стен) и начинается новый от грани текущей стены. Dimension-линия ставится
на **1000 мм** наружу от max наружной грани **сегмента**, не всего направления.

### Карта пропусков периметра

Элемент может быть **выделен** (`Selection.SetElementIds`), но **не получить** dimension-цепочку:

| Этап | Условие | Info-счётчик |
|------|---------|--------------|
| `WallCollinearClusterer` | Не `Wall` | `notWall` |
| `WallCollinearClusterer` | `Curve is not Line` (дуга/сплайн) | `notLinear` |
| `WallCollinearClusterer` | `TryGetOutwardFacadeFace` → false | `noFace` |
| `WallCollinearClusterer` | Сегмент из 1 стены после обрыва | `singleWallSeg` |
| `PerimeterDimensionService` | `walls.Count < 2` | `singleWallCluster` |
| `PerimeterDimensionService` | `refs < 2` | `refs<2` |
| `DimensionChainWriter` | `NewDimension` exception | `API` |

## Шаг 2 — размеры в помещениях

Помещения: `RoomBoundaryCollector.GetRoomsOnLevel(view)` — doc-wide по `GenLevel`, не view-scoped;
Далее: finish-контур → **единственный merge** (300 мм, per room, линия ближе к interior) → смещение **300 мм** внутрь → `NewDimension` (или отладочные `DetailLine`).

| Лог | Класс | Действие |
|-----|-------|----------|
| 2a | `RoomBoundaryCollector.GetRoomsOnLevel` | подсчёт помещений на `view.GenLevel` |
| 2b | `RoomBoundaryCollector.Collect` | IFC-контур (`ExporterIFCUtils`) + тесселляция + `RoomLineMerger.MergeFinishBoundaries` (300 мм, per room) |
| 2c | `RoomOffsetLineBuilder` | `ResolveRoomSideNormal` → offset `RoomOffsetMm` внутрь → группировка по (комната, каноническое направление, полоса `FinishBoundaryMergeMm`) в одну цепочку на сторону |
| 2d | `RoomDimensionService` / `PlanDebugGeometryService` | production: `EvaluateChain` + `NewDimension`; отладка: `DetailLine` через тот же offset |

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

**Отладка (временно).** `PlanDimensionOptions.UseDebugLines = true` — `PlanDebugGeometryService.Draw`
рисует `DetailLine` (merge-сегменты finish, смещённые на `RoomOffsetMm` внутрь):

- сегменты короче `100 мм` — **не рисуются**;
- merge finish выполняется **один раз** в `RoomBoundaryCollector`; offset — без повторного merge;
- **цвет линии — по помещению** (`PlanDebugLineHelper.GetRoomColor`).

Production: `PlanDimensionOptions.Production` — используется по умолчанию в `AutoDimensiondHandler`.

**Логирование.** Шаги 0–1c (периметр + размеры), 2a–2d (помещения).

**Merge** (`RoomLineMerger` → `ParallelLineMerger.MergeTowardRoomSide` + `ResolveInnermostPerpOffset`):

| Место | Порог Δperp / gap | Сторона объединённой линии |
|-------|-------------------|----------------------------|
| Finish-границы (`RoomBoundaryCollector`, per room) — **реализовано** | ≤ 300 мм | finish-линия **ближе к interior**; затем offset |
| Offset-цепочки (после удлинения, cross-room) — **запланировано** | ~1000 мм | ближе к interior; см. backlog P1 |

**Ограничения v1:** периметр и помещения — refs только с `Wall`; `OST_RoomSeparationLines` — в геометрии линии, без `Reference`.
Повторный запуск создаёт дубликаты размеров.

## Ограничения

- Периметр собирается по активному виду (`view.Id`), помещения — по документу с фильтром по `view.GenLevel`.
- `OST_RoomSeparationLines` участвуют в grid (как `LocationCurve`, `halfWidth = 0`); в выделение попадают только линии с пробой «снаружи». Элементы из связей не собираются.
- Кривые стены тесселируются и участвуют в выделении периметра; dimension по ним — только прямые `Line` (дуги пока пропуск).
- **Стена, обе стороны которой смотрят в замкнутое пространство, периметром не считается** — следствие топологического инварианта (лоджия/атриум/двор, запечатанный витражом).
- `GridMm` = 300 мм; на планах >100 м может понадобиться адаптивный шаг. 4-связность BFS оставляет тонкие диагональные щели «внутри».

## Известные дефекты

Раздутие диагональных стен, потеря тонких/безтолщинных и дуговых стен в растре —
исправлены (капсула вместо bbox, `halfWidth ≥ cellSize/2`, тесселляция дуг).
Одна проба на стену и порог кармана по площади — убраны.

**Инверсия inward-нормали на winding-обходе.** `TryResolveInwardNormalByWinding` переворачивал
нормаль ребра по направлению *сегмента* (`CanonicalGridDirection`), а не по обходу контура — на
«обратных» рёбрах CCW-полигона нормаль уезжала наружу; проба ±150 мм чинила знак не всегда
(обе стороны «внутри» для линий, смещённых глубоко в помещение — колонны/пилястры). Исправлено.

**Дыры-колонны в полигоне помещения.** Регистрировался только внешний loop (наибольшая площадь);
свободностоящая колонна даёт отдельный inner loop, а не выемку во внешнем контуре — сегменты
вокруг неё не находили ребро (`polygonMiss`) и решались только шаткой `GetRoomAtPoint`-лестницей
(первый однозначный ответ без перепроверки). Исправлено: `RegisterRoomPolygon` регистрирует все
loops (внешний CCW, дыры CW — polygon-with-holes), `IsPointInsidePolygon` — XOR по каждому loop.

Открытые:

| Дефект | Причина | Симптом |
|--------|---------|---------|
| Нестабильный origin сетки | Начало зависит от bbox модели, шаг жёсткий | Щель между блоками запечатывается непредсказуемо |
| Проёмы не штампуются | Дверь/окно — не занятая ячейка | Дыра в оболочке, заливка может утечь |
| ~~Пропуски не логируются на Info~~ | ~~Отброшенное на сборе не в логе~~ | исправлено: `Шаг 1b/1c пропуски` |
| Линия размера внутри здания | неверный знак outward / центроид смещён | периметральная цепочка «уезжает» внутрь |
| **Неверная / отсутствующая грань стены (room)** | ~~`GetSideFaces()[0]`~~ → `WallFaceReferenceHelper` | исправлено |
| **Дубли цепочек в одном помещении** | Кандидат на каждый граничный сегмент; противоположные `InwardNormal` не merge | 2+ линии на одно направление, одинаковый пролёт |
| **Cross-room merge не срабатывает** | `CanMerge` требует одинаковый `InwardNormal`; у соседних комнат через перегородку нормали противоположны | Коридорные цепочки не объединяются |
| **Кривые стены без refs** | `RoomDimensionService` принимает только `LocationCurve` + `Line` | Дуги/сплайны в контуре — пропуск refs |
| **Линии разделения без refs** | `OST_RoomSeparationLines` не дают `Reference` для `NewDimension` | Цепочки через такие границы — `refs<2` |
| ~~**Refs не на линии размера**~~ | ~~Грань выбрана неверно (нормаль ⟂ линии размера, а не ∥)~~ | исправлено: периметр — торцевые грани стен вместо боковых (`TryGetClosestParallelFace`); room — `AddParallelWallReferences` удалён, оставлен только `AddPerpendicularWallReferences` |

**Направление решения (периметр):** заменить булеву «снаружи» разметкой регионов
(двор/шахта/комната/улица — по достижимости и накрытию кровлей), чтобы вернуть стены
лоджий/дворов без порога по площади. Подробности — в истории `Docs/AutoDimension.md`.

## Запланированные исправления (размеры периметра)

> Выявлено при разборе пропусков dimension-цепочек и ступенчатых фасадов.
> P0 реализовано; P1+ — backlog.

| Приор. | Задача | Где | Суть исправления | Статус |
|--------|--------|-----|------------------|--------|
| P0 | Info-сводка пропусков | `WallCollinearClusterer`, `PerimeterDimensionService` | `Шаг 1b/1c пропуски: notWall, notLinear, noFace, singleWallSeg, refs<2, API` | реализовано |
| P0 | Сегментация по ±500 мм | `WallCollinearClusterer` | `faceOutward` vs `refOutward` сегмента (`PerimeterFacadeToleranceMm`); обрыв при выступе/отступе > 500 мм | реализовано |
| P0 | Константа tolerance | `PlanDimensionThresholds` | `PerimeterFacadeToleranceMm = 500` | реализовано |
| P0 | Разделение по стороне здания | `WallCollinearClusterer` | Стены делятся на `positiveSide`/`negativeSide` по знаку координаты наружной грани относительно центроида **до** сортировки вдоль оси — иначе противоположные фасады одного канонического направления перемешиваются и рвут сегмент почти на каждой стене | реализовано |
| P0 | Refs — торцевые грани, не боковая фасадная | `PerimeterDimensionService.TryBuildChain` | Reference должна иметь нормаль ∥ линии размера (торец стены), а не ⟂ (боковая фасадная грань) — иначе `Dimension` вырожден | реализовано |
| P0 | Проверка вырожденных `Dimension` | `DimensionChainWriter` | После `NewDimension` — суммарная длина сегментов ≈ 0 ⇒ `doc.Delete` + счётчик `вырождено` в логе, вместо тихого «создано» | реализовано |
| P0 | Ray-cast для торцевой грани (`FindReferencesByDirection` как альтернатива) | `WallFaceReferenceHelper.TryGetEndCapFaceByRay` | `ReferenceIntersector` (фильтр по `Wall.Id`, `FindReferenceTarget.Face`, любой `View3D` в документе) — реальное пересечение луча вместо алгебраической дистанции до плоскости, устойчиво к геометрии стыка/митра стен; fallback на `TryGetClosestParallelFace`, если `View3D` нет | реализовано |
| P1 | Debug-линии периметра | новый сервис или расширение debug | offset-линии сегментов до `NewDimension` (как `UseDebugLines` для room) | backlog |
| P1 | Криволинейные стены | `WallCollinearClusterer` + `TryBuildChain` | refs для дуговых участков периметра | backlog |
| P2 | Колонны на периметре | `PerimeterDimensionService` | endpoint refs или явный пропуск с логом | backlog |

### Порядок проверки (периметр)

1. План со **ступенчатым фасадом** (отступ 400 мм / 600 мм / 900 мм) — цепочка не должна объединять
   участки с Δperp > 500 мм; на 400 мм — в одном сегменте.
2. План с **балконом** (выступ) — аналогично.
3. Лог: `Шаг 1b: … сегментов` + `Шаг 1c итог: created/total` + `Шаг 1c пропуски: …`.
4. Сравнить count выделенных элементов vs refs в цепочках — расхождение объясняется таблицей «Карта пропусков».
5. Regression: прямоугольный контур — одна цепочка на сторону, без лишних обрывов.

## Запланированные исправления (размеры в помещениях)

> Выявлено при разборе алгоритма и сверке с [Building Coder — Dimension Walls by Iterating Faces](https://jeremytammik.github.io/tbc/a/0539_dim_walls_it_face.htm).
> Сначала проверить геометрию через `UseDebugLines`, затем закрывать по приоритету.

| Приор. | Задача | Где | Суть исправления |
|--------|--------|-----|------------------|
| ✅ P0 | Refs — только перпендикулярные стены | `RoomDimensionService` | `AddParallelWallReferences` (стены ∥ цепочке, грань ⟂ ей — неверная ориентация) удалён; `IsPerpendicular` — угловой допуск 5° вместо точного `1e-6`, симметрично с `IsParallel`. Реализовано. |
| ✅ P0 | Одна цепочка на направление на комнату | `RoomOffsetLineBuilder.GroupByRoomDirectionOffset` | Merge-сегменты одной комнаты, параллельного направления и близкого (`FinishBoundaryMergeMm`) `MergedPerpOffset` объединяются в одну offset-цепочку (along расширяется, refs собираются вместе) — вместо отдельной короткой цепочки на каждый разрыв finish-контура (дверь, ниша). Реализовано. |
| 🟡 P1 | Удлинение offset-линий | `RoomOffsetLineBuilder` (после offset) | +**500 мм** с каждой стороны вдоль оси — захватить перпендикулярные стены при сборе refs. |
| 🟡 P1 | Повторный merge offset-цепочек | новый pass после удлинения / `RoomLineMerger` | Пройти **все** линии помещений (не только per room), объединить коллинеарные и почти коллинеарные (порог **~1000 мм** Δperp + gap). Константа `OffsetLineMergeMm` зарезервирована, пока не используется. |
| 🟡 P1 | Дуговые / криволинейные стены | `RoomDimensionService` (refs) | IFC-контур уже тесселирует дуги; для refs — грань по геометрии или `FindReferencesByDirection`. |
| 🟡 P1 | Линии разделения помещений | `RoomDimensionService.CollectReferences` | Варианты: `DetailCurve` на finish-линии + endpoint refs; или `SpatialElementGeometryCalculator`; или пропуск с явным логом `Info`, а не только `Debug`. |
| 🟢 P2 | `FindReferencesByDirection` как альтернатива | новый helper или внутри `CollectReferences` | Луч по offset-линии перпендикулярно направлению цепочки → стабильные refs на ближайших гранях (Revit SDK / Building Coder). |
| 🟢 P2 | Удалить дубликаты при повторном запуске | `PlanDimensionCoordinator` | Опционально: удалять предыдущие auto-dimension / detail lines по маркеру или фильтру перед созданием. |
| ✅ — | Выключить отладку | `PlanDimensionOptions.Production` в handler | `AutoDimensiondHandler` использует `PlanDimensionOptions.Production` по умолчанию — room-размеры создаются как `NewDimension`, а не отладочные `DetailLine`. Реализовано. |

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

## Отвергнутые альтернативы

| Подход | Почему нет |
|--------|-----------|
| Concave hull (k-NN) по точкам | Зигзаг на замусоренном входе → ловит почти все стены |
| Convex hull | Сглаживает вогнутости → роняет балконы/L-углы |
| Двухпроходной (convex полоса → concave) | Частично, но нестабильно |
| Outermost overlap (глобальный/локальный) | Ступени и re-entrant формы дают «тень» главного фасада |
| Только min/max полосы | ~50% периметра между extrema теряется |
| Hull recovery + `IsOutwardFacing2D` | Массово возвращает internal |
| Cull «средних полос» | Удаляет настоящие ступенчатые наружные стены |
| Ray-escape | Ложные срабатывания на сетке |
| `WallType.Function` | Не проставлен в моделях заказчика |
| `EnergyAnalysisDetailModel` | Требует Room/Space, мутирует документ, медленно |
| Room/Space boundaries как основной источник | Комнаты часто не размещены |
| `BooleanOperationsUtils` (union солидов) | Хрупко на совпадающих гранях, медленно |
| Обход внешней грани графа осей | Оси не образуют чистый планарный граф |
| Морфогенный градиент | Меняет одну магическую константу на другую |
| Апоптоз (считать всё наружным, отсекать) | Нет критерия остановки |
| Точная полигональная булева (Clipper2) | Внешняя зависимость — только если растр перестанет тюниться |

## Диагностика

- Пропуски на виде → скрытые стены в логе `PlanViewElementCollector`, crop box отключён.
- Ложные interior/exterior → `MarginMm`/`GridMm` или «Известные дефекты» выше.
- `Шаг 2a: помещений=0` → помещения не на `view.GenLevel`, либо неразмещены/Not Enclosed (`Area == 0`).
- Некорректные/лишние линии → «Запланированные исправления», чеклист; лог `Цепочка #i: refs=…`.
- `refs<2` в `Пропуск:` → P0: выбор грани; P1: кривые стены / линии разделения.

## Константы

Все пороги merge и отступы (мм) — **`PlanDimensionThresholds.cs`** (`AutoDimensionModule/Core/`). Редактировать вручную перед сборкой.

| Константа | Значение | Назначение |
|-----------|----------|------------|
| `FinishBoundaryMergeMm` | 300 | merge finish-границ и отладочных линий (Δperp + gap) |
| `PerimeterCollinearGapMm` | 200 | разрыв вдоль оси между стенами одного направления |
| `PerimeterFacadeToleranceMm` | 500 | max &#124;Δperp&#124; наружных граней в одном сегменте периметра |
| `PerimeterOffsetMm` | 1000 | отступ dimension-цепочки периметра наружу от фасадных граней |
| `OffsetLineMergeMm` | 500 | зарезервировано: повторный merge offset-цепочек (план ~1000 мм, см. backlog) |
| `RoomOffsetMm` | 300 | отступ dimension-/отладочной линии от finish |
| `MinBoundarySegmentMm` | 100 | отладка: мин. длина сегмента для отрисовки |
| `EndCapRayMarginMm` | 50 | отступ начала луча снаружи торца стены (`TryGetEndCapFaceByRay`, `ReferenceIntersector`) |
| `EndCapProbeInsetMm` | 10 | отступ пробы внутрь от торца стены (fallback `TryGetClosestParallelFace` без `View3D`) |
| `ElementMatchToleranceMm` | 300 | сопоставление IFC и BoundarySegment |
| `EndpointGapMm` | 200 | стыковка refs на концах цепочки |
| `RoomInteriorStepMm` | 50 | база лестницы GetRoomAtPoint: ×1, ×2, ×3 → 50 / 100 / 150 мм |
| `RoomPolygonProbeMm` | 150 | единственная проба `IsPointInsidePolygon` от finish |
| `RoomSideProbeMm` | 150 | (= `RoomInteriorStepMm × 3`) max шаг GetRoomAtPoint |

Прочие константы (сетка периметра, палитра цветов):

| Константа | Значение | Где |
|-----------|----------|-----|
| `GridMm` | 300 мм | шаг сетки (`PerimeterElementFinder`) |
| `ColumnHalfWidthMm` | 150 мм | штамп колонны (`LocationPoint` ± радиус) |
| `MarginMm` | 1000 мм | отступ bbox (`GridFloodFill.Build`) |
| `UseDebugLines` | `true` (default) | room: `PlanDebugGeometryService`; `false` → `RoomDimensionService` |
| `CreatePerimeterDimensions` | `true` (default) | `PlanDimensionOptions`; шаг 1c |
| `CreateRoomDimensions` | `true` (default) | `PlanDimensionOptions`; шаг 2 (debug или production) |
| `DebugLineWeight` | 5 | вес отладочных линий (1–16) |
| `RoomPalette` | 8 цветов | цвет линии по индексу помещения (`PlanDebugLineHelper.GetRoomColor`): красный/зелёный/синий/оранжевый/фиолетовый/голубой/коричневый/чёрный |

## Логи

`Logs/DIM/{DocumentName} DIM.log` (`LogManager.Initialize(revitFileName, "DIM")` в `AutoDimensiondHandler`)

## Исходники

- [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md)
- [`AutoDimensionModule/Services/PerimeterElementFinder.cs`](../AutoDimensionModule/Services/PerimeterElementFinder.cs)
- [`AutoDimensionModule/Services/WallCollinearClusterer.cs`](../AutoDimensionModule/Services/WallCollinearClusterer.cs)
- [`AutoDimensionModule/Models/PerimeterDimensionModels.cs`](../AutoDimensionModule/Models/PerimeterDimensionModels.cs)
- [`AutoDimensionModule/Services/PerimeterDimensionService.cs`](../AutoDimensionModule/Services/PerimeterDimensionService.cs)
- [`AutoDimensionModule/Services/GridFloodFill.cs`](../AutoDimensionModule/Services/GridFloodFill.cs)
- [`AutoDimensionModule/Services/PlanViewElementCollector.cs`](../AutoDimensionModule/Services/PlanViewElementCollector.cs)
- [`AutoDimensionModule/Services/RoomBoundaryCollector.cs`](../AutoDimensionModule/Services/RoomBoundaryCollector.cs)
- [`AutoDimensionModule/Services/RoomOffsetLineBuilder.cs`](../AutoDimensionModule/Services/RoomOffsetLineBuilder.cs)
- [`RevitUtils/Helpers/GeometryHelper.cs`](../RevitUtils/Helpers/GeometryHelper.cs) — `ResolveRoomSideNormal`, `RegisterRoomPolygon` (polygon-with-holes)
- [`RevitUtils/Helpers/WallFaceReferenceHelper.cs`](../RevitUtils/Helpers/WallFaceReferenceHelper.cs) — GetClosestFace (Building Coder)
- [`RevitUtils/Helpers/ParallelLineMerger.cs`](../RevitUtils/Helpers/ParallelLineMerger.cs)
- [`AutoDimensionModule/Services/DimensionChainWriter.cs`](../AutoDimensionModule/Services/DimensionChainWriter.cs)
- [`AutoDimensionModule/Services/PlanDebugGeometryService.cs`](../AutoDimensionModule/Services/PlanDebugGeometryService.cs)
- [`AutoDimensionModule/Services/RoomDimensionService.cs`](../AutoDimensionModule/Services/RoomDimensionService.cs)

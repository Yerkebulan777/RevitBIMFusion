# Авторазмеры наружных стен

Команда ribbon **Auto Dimension** (`AutoDimensionCommand` → `AutoDimensiondHandler` → `PlanDimensionCoordinator`).
Работает только на **активном виде плана**. Оси Grid **не участвуют**.

> **На этом этапе** наружные размерные цепочки по периметру здания убраны — команда **выделяет**
> наружные элементы периметра и **ставит размеры в помещениях**. Шаги «кластеризация наружных
> стен» и «наружная размерная цепочка» ниже описывают убранную (но восстановимую по git-истории)
> часть пайплайна: `WallCollinearClusterer`, `DimensionService`, `WallExteriorGeometry`.

## Конвейер (текущий)

```mermaid
flowchart LR
  A[PlanViewElementCollector] --> B[PerimeterElementFinder]
  B --> C[Selection.SetElementIds]
  R[GetRoomsInView<br/>doc-wide по GenLevel] --> D[RoomBoundaryCollector]
  D --> E[RoomOffsetLineBuilder]
  E --> F[RoomOffsetLineMerger]
  F --> G[RoomDimensionService]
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
7. Колонны/фрейминг/линии разделения: периметр если проба от точки/оси попадает в «снаружи». Линии разделения внутри контура здания обе стороны «внутри» → не выделяются; дополнительно запечатывают grid между комнатами. Dimension — только `Wall` (после восстановления `DimensionService`).

`WallType.Function` не используется.

## Шаг 2 — размеры в помещениях

Помещения собираются **по документу** (`FilteredElementCollector(doc)` + `RoomFilter` +
`ElementLevelFilter(view.GenLevel)`), а не view-scoped — поэтому видимость категории
Помещения, Phase Filter и настройки VG на этот сбор **не влияют**. Отбираются только
`Room` с `LocationPoint` и `Area > 0` (неразмещённые и Not Enclosed отбрасываются).
Далее: `GetBoundarySegments(Finish)` → линии отступа **500 мм** внутрь от finish-границы
вдоль каждого граничного отрезка → merge → `doc.Create.NewDimension`.

| Подшаг | Класс | Действие |
|--------|-------|----------|
| 2a | `RoomBoundaryCollector` | finish-контур, тесселляция дуг, центроид |
| 2b | `RoomOffsetLineBuilder` | нормаль к центроиду, `PerpOffset = finish + 500 мм` |
| 2c | `RoomOffsetLineMerger` | объединение коллинеарных и параллельных (Δ ≤ 500 мм) линий |
| 2d | `RoomDimensionService` | interior face refs + `NewDimension` |

**Merge:**

| Режим | Δ `perpOffset` | Позиция объединённой линии |
|-------|----------------|----------------------------|
| Коллинеарный | ≤ `CollinearGapMm` (200 мм) | `max(perpOffset)` (≈ одна прямая) |
| Параллельный | 200 мм < Δ ≤ `ParallelMergeMaxMm` (500 мм) | `max(perpOffset)` — ≥ 500 мм от **каждой** стены группы |

Cross-room merge: соседние помещения (общий `ElementId` границы), перегородка **⊥** направлению линии.
Δ > 500 мм — отдельные цепочки.

**Ограничения v1:** ссылки только с `Wall`; `OST_RoomSeparationLines` — в геометрии линии, без `Reference`.
Повторный запуск создаёт дубликаты размеров.

## Убрано на этом этапе

Шаги 2–3 ниже описывают код, удалённый из `PlanDimensionCoordinator` (доступен в git-истории).

### Шаг 2 — кластеры (`WallCollinearClusterer`)

| Уровень | Критерий | Константа |
|---------|----------|-----------|
| 1 | Направление оси (`CanonicalGridDirection`, 5°) | — |
| 2 | Смещение вдоль перпендикуляра | `CollinearGapMm = 200` мм |

Кластер с **< 2** стен — пропускается.

### Шаг 3 — цепочка размера (`DimensionService`)

1. `HostObjectUtils.GetSideFaces(..., Exterior)` — references граней.
2. Знак «наружу» и отступ — центроид **всех стен уровня** + центры exterior-граней (`WallExteriorGeometry`).
3. Отступ цепочки: `OffsetMm = 1000` мм.

## Ограничения

- Периметр собирается по активному виду (`view.Id`), помещения — по документу с фильтром по `view.GenLevel`.
- `OST_RoomSeparationLines` участвуют в grid (как `LocationCurve`, `halfWidth = 0`); в выделение попадают только линии с пробой «снаружи». Элементы из связей не собираются.
- Кривые стены тесселируются и участвуют в выделении периметра наравне с прямыми; расстановка размеров по ним — только после восстановления `DimensionService`.
- **Стена, обе стороны которой смотрят в замкнутое пространство, периметром не считается** — следствие топологического инварианта (лоджия/атриум/двор, запечатанный витражом).
- `GridMm` = 300 мм; на планах >100 м может понадобиться адаптивный шаг. 4-связность BFS оставляет тонкие диагональные щели «внутри».

## Известные дефекты

Раздутие диагональных стен, потеря тонких/безтолщинных и дуговых стен в растре —
исправлены (капсула вместо bbox, `halfWidth ≥ cellSize/2`, тесселляция дуг).
Одна проба на стену и порог кармана по площади — убраны.

Открытые:

| Дефект | Причина | Симптом |
|--------|---------|---------|
| Нестабильный origin сетки | Начало зависит от bbox модели, шаг жёсткий | Щель между блоками запечатывается непредсказуемо |
| Проёмы не штампуются | Дверь/окно — не занятая ячейка | Дыра в оболочке, заливка может утечь |
| Пропуски не логируются на Info | Отброшенное на сборе не в логе | «Обработано N стен» без списка проигнорированных |
| Линия размера внутри здания | `Wall.Orientation`/центроид кластера ненадёжны | — (актуально после восстановления размеров) |

**Направление решения:** заменить булеву «снаружи» разметкой регионов
(двор/шахта/комната/улица — по достижимости и накрытию кровлей), чтобы вернуть стены
лоджий/дворов без порога по площади. Подробности — в истории `Docs/AutoDimension.md`.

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
- `Помещения: 0` в логе → помещения не на `view.GenLevel`, либо неразмещены/Not Enclosed (`Area == 0`). Видимость категории и Phase Filter на этот сбор не влияют (сбор doc-wide).

## Константы

| Константа | Значение | Где |
|-----------|----------|-----|
| `GridMm` | 300 мм | шаг сетки (`PerimeterElementFinder`) |
| `ColumnHalfWidthMm` | 150 мм | штамп колонны (`LocationPoint` ± радиус) |
| `MarginMm` | 1000 мм | отступ bbox (`GridFloodFill.Build`) |
| `RoomOffsetMm` | 500 мм | отступ линии от finish-стены (`RoomOffsetLineBuilder`) |
| `ParallelMergeMaxMm` | 500 мм | max Δ для parallel-merge (`RoomOffsetLineMerger`) |
| `CollinearGapMm` | 200 мм | merge вдоль оси и коллинеарный merge (`RoomOffsetLineMerger`) |
| `OffsetMm` | 1000 мм | наружная линия размера (убрано) |

## Логи

`Logs/DIMENSION/{DocumentName} DIMENSION.log`

## Исходники

- [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md)
- [`AutoDimensionModule/Services/PerimeterElementFinder.cs`](../AutoDimensionModule/Services/PerimeterElementFinder.cs)
- [`AutoDimensionModule/Services/GridFloodFill.cs`](../AutoDimensionModule/Services/GridFloodFill.cs)
- [`AutoDimensionModule/Services/PlanViewElementCollector.cs`](../AutoDimensionModule/Services/PlanViewElementCollector.cs)
- [`AutoDimensionModule/Services/RoomBoundaryCollector.cs`](../AutoDimensionModule/Services/RoomBoundaryCollector.cs)
- [`AutoDimensionModule/Services/RoomOffsetLineBuilder.cs`](../AutoDimensionModule/Services/RoomOffsetLineBuilder.cs)
- [`AutoDimensionModule/Services/RoomOffsetLineMerger.cs`](../AutoDimensionModule/Services/RoomOffsetLineMerger.cs)
- [`AutoDimensionModule/Services/RoomDimensionService.cs`](../AutoDimensionModule/Services/RoomDimensionService.cs)

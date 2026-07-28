# Авторазмеры наружных стен

Команда ribbon **Auto Dimension** (`AutoDimensionCommand` → `AutoDimensiondHandler` → `PlanDimensionCoordinator`).

Работает только на **активном виде плана**. Оси Grid **не участвуют**.

> **На этом этапе** расстановка размеров убрана — команда только находит и **выделяет**
> наружные элементы периметра. Шаги «кластеризация» и «размерная цепочка» ниже описывают
> убранную (но восстановимую по git-истории) часть пайплайна: `WallCollinearClusterer`,
> `DimensionService`, `WallExteriorGeometry`.

## Конвейер (текущий)

```text
Стены, колонны и каркас уровня вида
  → фильтр периметра (grid + flood-fill «снаружи», PerimeterElementFinder)
  → выделение найденных элементов на виде
```

```mermaid
flowchart LR
  A[PlanViewElementCollector] --> B[PerimeterElementFinder]
  B --> C[Selection.SetElementIds]
```

## Шаг 0 — сбор геометрии (`PlanViewElementCollector`)

По **активному виду** (`CollectElements(view.Id)` + категории), **без** фильтра по `GenLevel`:

| Источник | В периметр (размеры) | В grid/flood-fill |
|----------|----------------------|-------------------|
| `OST_Walls`, `OST_StructuralColumns`, `OST_StructuralFraming` на виде (в т.ч. скрытые) | да, после фильтра flood-fill | футпринт (axis ± halfWidth / bbox) |
| `OST_RoomSeparationLines` (room separation) | нет | игнорируется |

Скрытые на виде элементы **участвуют** в разметке grid и могут попасть в периметр. Перед сбором команда **отключает crop box** на виде (`CropBoxActive = false`), иначе `CollectElements(view.Id)` не видит элементы за пределами обрезки.

## Шаг 1 — периметр (`PerimeterElementFinder`)

Grid + flood-fill «снаружи» (`GridFloodFill`). Периметрная стена отличается тем, что пространство за её **наружной** гранью соединяется с бесконечным «снаружи»; внутренняя перегородка открывается в замкнутую комнату.

> Детальный разбор дефектов и план устранения: [`Docs/ExteriorWallDetection.md`](ExteriorWallDetection.md).

1. Для каждой **прямой** стены (`Wall` с `LocationCurve`/`Line`) — отрезок оси + `wall.Orientation` (наружу) + `wall.Width`. Дуговые/сплайновые стены и не-`Line` каркас тесселлируются (`Curve.Tessellate()`) в seal-only отрезки: запечатывают grid, но не участвуют в классификации/dimensioning.
2. Колонны (`FamilyInstance`/`LocationPoint`) — bbox.
3. Bounding box всех футпринтов → целочисленная сетка шага `GridMm` = **300 мм**, с отступом `MarginMm` = **1000 мм** (граница сетки гарантированно «снаружи»).
4. Отметить занятыми ячейки футпринтов: **дистанция-до-отрезка** (капсула — прямоугольник + скруглённые торцы), не axis-aligned bbox — иначе диагональная стена раздувается до ×√2. `halfWidth` поднимается минимум до половины ячейки, поэтому тонкие/безтолщинные стены (curtain wall) тоже запечатывают grid — `MinWallThicknessMm`-фильтр убран.
5. **BFS flood-fill** с границы сетки по 4-соседям через свободные ячейки → «снаружи». Замкнутые карманы (комнаты, колодцы) недостижимы.
6. Стена = периметр iff probe-ячейка `axisMid ± Orientation × (halfWidth + GridMm)` помечена «снаружи» (пробуются обе стороны — `Wall.Orientation` flip-state ненадёжен).
7. Колонны/фрейминг: периметр если ячейка рядом с bbox «снаружи» (грубая классификация; они **не dimensionятся** — `DimensionService` фильтрует до `Wall`).

`WallType.Function` не используется.

## Убрано на этом этапе

Шаги 2–3 ниже описывают код, удалённый из `PlanDimensionCoordinator` (доступен в git-истории).

## Шаг 2 — кластеры (`WallCollinearClusterer`)

| Уровень | Критерий | Константа |
|---------|----------|-----------|
| 1 | Направление оси (`CanonicalGridDirection`, 5°) | — |
| 2 | Смещение вдоль перпендикуляра | `CollinearGapMm = 200` мм |

Кластер с **< 2** стен — пропускается.

## Шаг 3 — цепочка размера (`DimensionService`)

1. `HostObjectUtils.GetSideFaces(..., Exterior)` — references граней.
2. Знак «наружу» и отступ — центроид **всех стен уровня** + центры exterior-граней (`WallExteriorGeometry`).
3. Отступ цепочки: `OffsetMm = 1000` мм.

## Ограничения

- Только активный вид; сбор по `view.Id`, не по `GenLevel`.
- Room separation **игнорируется** полностью (не в grid, не в периметр).
- Grid + flood-fill корректен для **любой формы** здания (L/балкон/двор) — внутренние перегородки автоматически отбрасываются (открываются в комнату, недостижимую flood-fill).
- Кривые стены не dimensionятся (`WallCollinearClusterer` — только `Line`); в grid их футпринт тесселлируется в отрезки (seal-only), не аппроксимируется bbox.
- `ponytail:` потолки — `GridMm` = 300 мм (баланс точности/скорости; на >100 м планах адаптивно увеличить); 4-связность BFS оставляет тонкие диагональные щели «внутри».

## Логи

`Logs/DIMENSION/{DocumentName} DIMENSION.log`

---

## Известные некорректности и отвергнутые подходы

> Текущая production-стратегия: **grid + flood-fill «снаружи»** (`GridFloodFill`) — дискретизированный union footprint.
> Заменяет точечный hull, который на реальных планах либо зигзагал (мусор во входе), либо сглаживал вогнутости. Реализует давнюю рекомендацию «boundary walk / union footprint вместо k-NN hull» (см. ниже).

### Сводка симптомов

| Симптом | Вероятная причина |
|---------|-------------------|
| ~~Внутренние перегородки в периметре~~ | ~~Hull по всем стенам~~ — устранено flood-fill |
| ~~Пропуск балконов/L-углов~~ | ~~Convex hull сглаживает вогнутости~~ — устранено flood-fill |
| Линия размера внутри здания | `Wall.Orientation` первой стены / центроид кластера |
| Пропуск стен на виде | Активный crop box до команды — элементы за пределами обрезки не попадают в `CollectElements(view.Id)` |

### Отвергнутые альтернативы периметра

| Подход | Проблема |
|--------|----------|
| Concave hull (k-NN) по точкам | Зигзаг на замусоренном входе (внутренние стены) → ловит почти все стены |
| Convex hull | Сглаживает вогнутости → роняет балконы/L-углы |
| Двухпроходной (convex полоса → concave) | Промежуточный: частично, но нестабильно |
| Outermost overlap (глобальный/локальный) | Ступени и re-entrant; «тень» главного фасада |
| Только min/max полосы | ~50% периметра между extrema |
| Hull recovery + `IsOutwardFacing2D` | Массово возвращает interior |
| Cull «средних полос» | Удаляет ступенчатые наружные |
| Ray-escape | Сетка: parallel/perpendicular ложные срабатывания |
| `WallType.Function` | Не проставлен в моделях (требование заказчика) |

### Принятые решения по смежным задачам

- **Скрытые на виде элементы:** `PrepareElementVisibility` перед hull; коллектор — `CollectElements(view.Id)` без `ElementLevelFilter`; crop box отключается в `PrepareCategoryVisibility`.
- **Room separation:** только точки для hull (`BuiltInCategory.OST_RoomSeparationLines`).
- **Сторона линии размера:** центроид уровня + `GetSideFaces`, не `Orientation` первой стены.

### Рекомендации при доработке

1. При пропусках — проверить скрытые стены в логе collector; убедиться, что crop box отключён.
2. При ложных interior — увеличить `MarginMm` или `GridMm` (см. константы).
3. Тест: синтетическое П-образное здание (4 наружные + 1 внутренняя перегородка) — внутренняя не должна стать периметром (комната недостижима flood-fill).

### Константы

| Константа | мм | Где |
|-----------|-----|-----|
| `GridMm` | 300 | шаг сетки `GridFloodFill` |
| `MarginMm` | 1000 | отступ bbox сетки (`GridFloodFill.Build`) |
| `CollinearGapMm` | 200 | кластеризация |
| `OffsetMm` | 1000 | линия размера |

## Исходники

[`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md)

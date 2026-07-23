# Авторазмеры наружных стен

Команда ribbon **Auto Dimension** (`AutoDimensionCommand` → `AutoDimensiondHandler` → `PlanDimensionCoordinator`).

Работает только на **активном виде плана**. Оси Grid **не участвуют** — размеры ставятся по **наружным граням стен**.

## Конвейер

```text
Стены, колонны и каркас уровня вида (+ room separation для hull)
  → фильтр периметра (concave hull, PerimeterElementFinder)
  → кластеризация по коллинеарности
  → одна размерная цепочка на каждую прямую линию фасада
```

```mermaid
flowchart LR
  A[PlanViewElementCollector] --> B[PerimeterElementFinder]
  B --> C[WallCollinearClusterer]
  C --> D[DimensionService]
  D --> E[Dimension chain]
```

## Шаг 0 — сбор геометрии (`PlanViewElementCollector`)

По **уровню** вида (`view.GenLevel`), **без** фильтра видимости на виде:

| Источник | В периметр (размеры) | В concave hull |
|----------|----------------------|----------------|
| `OST_Walls`, `OST_StructuralColumns`, `OST_StructuralFraming` уровня (в т.ч. скрытые на виде) | да, после фильтра hull | углы наружной грани / footprint |
| `OST_RoomSeparationLines` (room separation) | нет | концы линий |

Скрытые на виде элементы **участвуют** в построении hull и могут попасть в периметр.

## Шаг 1 — периметр (`PerimeterElementFinder`)

Для каждого **линейного** элемента (стена, балка):

1. Углы **наружной грани** — концы `LocationCurve`, смещённые наружу (стены: `Width/2` по `Wall.Orientation`; каркас: половина ширины по bbox).
2. Для **колонн** (`LocationPoint`) — углы footprint bbox в плане.
3. В облако точек добавляются концы **room separation** (`LocationCurve`, не `Wall`/`FamilyInstance`).
4. По всем точкам строится **concave hull** (k-NN, `ConcaveHullHelper`; k = max(3, ⌊√n⌋)).
5. Элемент **периметрный**, если отрезок его наружной грани / ребро footprint параллелен ребру hull и имеет перекрытие ≥ max(**200 мм**, 15% длины). Слияние углов hull — **150 мм**.

Криволинейные элементы и элементы с нулевой нормалью пропускаются. `WallType.Function` не используется.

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

> В `PlanDimensionCoordinator` временно: `TryDrawDebugChainLine` вместо `TryCreateChain`.

## Ограничения

- Только активный вид; уровень вида обязан быть задан (`GenLevel`).
- Room separation влияет **только на hull**, не становится опорой размера.
- Concave hull по **всем** стенам уровня: внутренние перегородки могут давать ложные рёбра hull (см. раздел ниже).
- Кривые стены не размечаются.

## Логи

`Logs/DIMENSION/{DocumentName} DIMENSION.log`

---

## Известные некорректности и отвергнутые подходы

> Текущая production-стратегия: **простой concave hull** + сбор **всех стен уровня** + room separation.  
> Ниже — эксперimentы, которые пробовали между hull-итерациями (2026-03).

### Сводка симптомов

| Симптом | Вероятная причина |
|---------|-------------------|
| Внутренние перегородки в периметре | Hull по всем стенам; внутренние углы формируют ложные рёбра |
| Пропуск ступенек | Seed min/max, cull «средних полос», строгий endpoint-on-hull |
| Линия размера внутри здания | `Wall.Orientation` первой стены / центроид кластера |
| Пропуск стен на виде | Сбор только `CollectElements(view.Id)` — скрытые не попадали в hull |

### Отвергнутые альтернативы периметра

| Подход | Проблема |
|--------|----------|
| Outermost overlap (глобальный/локальный) | Ступени и re-entrant; «тень» главного фасада |
| Только min/max полосы | ~50% периметра между extrema |
| Hull recovery + `IsOutwardFacing2D` | Массово возвращает interior |
| Cull «средних полос» | Удаляет ступенчатые наружные |
| Ray-escape | Сетка: parallel/perpendicular ложные срабатывания |
| `WallType.Function` | Не проставлен в моделях (требование заказчика) |

### Принятые решения по смежным задачам

- **Скрытые на виде элементы:** `PlanViewElementCollector` — union view + level collector, не только `CollectElements(view.Id)`.
- **Room separation:** только точки для hull (`BuiltInCategory.OST_RoomSeparationLines`).
- **Сторона линии размера:** центроид уровня + `GetSideFaces`, не `Orientation` первой стены.

### Рекомендации при доработке hull

1. Не возвращать cull «средних полос» без топологии контура.
2. При ложных interior — hull только по seed / без interior corners, или фильтр «строго внутри».
3. При пропусках — проверить скрытые стены и room separation в логе collector.
4. Долгосрочно: boundary walk или union footprint вместо k-NN hull.

### Константы

| Константа | мм | Где |
|-----------|-----|-----|
| `CornerMergeMm` | 150 | hull merge |
| `EdgeMatchMm` | 200 | `SegmentOnBoundary2D` |
| `CollinearGapMm` | 200 | кластеризация |
| `OffsetMm` | 1000 | линия размера |

## Исходники

[`DimensionModule/AGENTS.md`](../DimensionModule/AGENTS.md)

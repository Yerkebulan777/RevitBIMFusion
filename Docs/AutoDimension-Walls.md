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

По **активному виду** (`CollectElements(view.Id)` + категории), **без** фильтра по `GenLevel`:

| Источник | В периметр (размеры) | В concave hull |
|----------|----------------------|----------------|
| `OST_Walls`, `OST_StructuralColumns`, `OST_StructuralFraming` на виде (в т.ч. скрытые) | да, после фильтра hull | `Location` (концы оси / точка) |
| `OST_RoomSeparationLines` (room separation) | нет | концы линий |

Скрытые на виде элементы **участвуют** в построении hull и могут попасть в периметр. Перед сбором команда **отключает crop box** на виде (`CropBoxActive = false`), иначе `CollectElements(view.Id)` не видит элементы за пределами обрезки.

## Шаг 1 — периметр (`PerimeterElementFinder`)

Для каждого **линейного** элемента (стена, балка, room separation):

1. Точки hull — концы `LocationCurve` (`Line`) или тесселяция дуги/сплайна (`Curve.Tessellate()`).
2. Для **колонн** (`LocationPoint`) — точка вставки.
3. По всем точкам строится **concave hull** (k-NN, `ConcaveHullHelper`; k = max(3, ⌊√n⌋)).
4. Элемент **периметрный**, если любой сегмент оси (или вся `Line`) параллелен ребру hull с перекрытием ≥ max(**300 мм**, 15% длины), либо точка колонны не дальше **300 мм** от контура. Слияние углов hull — **150 мм**.

`WallType.Function` не используется.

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

- Только активный вид; сбор по `view.Id`, не по `GenLevel`.
- Room separation влияет **только на hull**, не становится опорой размера.
- Concave hull по **всем** стенам уровня: внутренние перегородки могут давать ложные рёбра hull (см. раздел ниже).
- Кривые стены участвуют в hull; размерные цепочки для них пока не строятся (`WallCollinearClusterer` — только `Line`).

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
| Пропуск стен на виде | Активный crop box до команды — элементы за пределами обрезки не попадают в `CollectElements(view.Id)` |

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

- **Скрытые на виде элементы:** `PrepareElementVisibility` перед hull; коллектор — `CollectElements(view.Id)` без `ElementLevelFilter`; crop box отключается в `PrepareCategoryVisibility`.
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
| `EdgeMatchMm` | 300 | `SegmentOnBoundary2D`, `DistanceToBoundary2D` |
| `CollinearGapMm` | 200 | кластеризация |
| `OffsetMm` | 1000 | линия размера |

## Исходники

[`DimensionModule/AGENTS.md`](../DimensionModule/AGENTS.md)

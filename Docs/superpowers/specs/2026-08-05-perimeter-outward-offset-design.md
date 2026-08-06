# Perimeter outward offset (debug contour)

> **Superseded** by [`2026-08-06-perimeter-simple-line-offset-design.md`](2026-08-06-perimeter-simple-line-offset-design.md):
> вместо офсета замкнутого контура + стыковки углов — простой per-line `CreateOffset`.

## Цель

Чёрные debug-линии шага 1c рисовать не по осям, а по контуру, смещённому **наружу на `PerimeterOffsetMm` (1000 мм)** от текущих валидных сторон `PerimeterContour`.

## Решения brainstorming

| Вопрос | Выбор |
|--------|-------|
| Что рисовать | **A** — заменить чёрные линии офсетом (не доп. слой) |
| База офсета | **A** — от осевых `ContourLines`, не от фасадной грани |
| Неполный контур | **C** — офсетить замкнутые циклы и непрерывные цепочки; одиночки/обломки без офсета |
| Алгоритм | Revit `CreateOffset` + стыковка углов пересечением |

## Поведение

### Пайплайн

```text
PerimeterContour.Build → ContourLines (оси)
  → PlanarMath.OrderContiguousComponents
  → для каждого компонента:
       цикл (≥3, first↔last ≤ gap) или цепочка (≥2):
         CreateOffset(±d) + пересечение соседних → trimmed
       иначе: исходные Line без офсета
  → DrawLines(чёрный)
HangLines — без изменений (красные оси)
```

### Знак дистанции (наружу)

- **Замкнутый цикл:** собрать `CurveLoop`, если `!IsCounterclockwise(BasisZ)` → `distance = -d` (как в эталонном сниппете: CCW + positive = наружу при нормали Z).
- **Открытая цепочка:** знак выбирается так, чтобы midpoint первой смещённой стороны был **дальше** от центроида всех `ContourLines`, чем исходный midpoint (прокси «снаружи здания»).

### Углы

- Соседние offset-линии: `Line.Intersect` → новая `Line.CreateBound(start, end)`.
- Открытая цепочка: внутренние углы стыкуются; на концах — точки с `CreateOffset` без пересечения с «соседом».
- Нет пересечения / короткая кривая → эта сторона остаётся без trim (offset-отрезок как есть) или пропускается с warning; остальные стороны компонента не откатываются.

### Пороги

- Дистанция: `DimensionThresholds.PerimeterOffsetMm` (уже есть).
- Замыкание first↔last: `DimensionThresholds.EndpointGapMm` (200 мм) — тот же порядок, что стыковка refs.
- mm→foot: в helper офсета (один раз).

## Компоненты

| Файл | Роль |
|------|------|
| `GeometryUtils/PlanarMath.cs` | `OrderContiguousComponents` — список цепочек; `OrderContiguousSegments` = flatten |
| `GeometryUtils.Tests/PlanarMathTests.cs` | квадрат → 1 цикл; два отрезка → 2 компоненты / одна цепь |
| `AutoDimensionModule/Services/PerimeterContourOffset.cs` | Revit-адаптер: Line → planar → offset → Line |
| `AutoDimensionModule/Services/PerimeterDimensionService.cs` | перед Draw: `Apply` на `ContourLines` |
| `Docs/AutoDimension.md`, `AGENTS.md` | шаг 1c: чёрный = офсет наружу |

## Не меняется

- `PerimeterContour`, flood, rooms, красные hang, число `PerimeterOffsetMm`.

## Риски

- Почти параллельные соседние стороны после офсета → `Intersect` fails → fallback на untrimmed offset.
- Центроид на вогнутом плане может дать «внутрь» на отдельных шпорах — приемлемо для debug; HITL на реальных моделях.
- `CreateOffset` на очень коротких сторонах — ShortCurveTolerance.

## Вне scope

- Офсет от фасадной грани (полутолщина + 1000).
- Реальные Dimension (только debug DetailLine).
- Офсет красных hang.

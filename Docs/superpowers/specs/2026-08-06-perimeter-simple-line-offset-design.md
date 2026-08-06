# Perimeter simple line offset (debug contour)

> Заменяет [`2026-08-05-perimeter-outward-offset-design.md`](2026-08-05-perimeter-outward-offset-design.md):
> офсет **отдельных линий**, не замкнутого контура.

## Цель

Чёрные debug-линии шага 1c — осевые `ContourLines`, каждая независимо:

1. смещена **наружу на `PerimeterOffsetMm` (1000 мм)**;
2. удлинена на **`PerimeterOffsetLineExtensionMm` (150 мм) с каждого конца** вдоль оси.

Без сборки циклов/цепочек и без стыковки углов.

## Решения brainstorming

| Вопрос | Выбор |
|--------|-------|
| Что рисовать | заменить чёрные линии офсетом (не доп. слой) |
| База офсета | от осевых `ContourLines` |
| Единица офсета | **каждая сторона отдельно** (`CreateOffset`), не компонент контура |
| Направление | **A** — наружу (знак по центроиду); без стыковки углов |
| Углы | **не стыковать** — зазоры/нахлёсты на углах допустимы для debug |
| Одиночки | тоже офсетятся (раньше passthrough без офсета) |
| После offset | удлинить на 150 мм **с каждой стороны** вдоль направления линии |

## Поведение

### Пайплайн

```text
PerimeterContour.Build → ContourLines (оси)
  → для каждой Line:
       знак ±d по центроиду (midpoint дальше от центра)
       CreateOffset(signedDistance, BasisZ) → offsetLine
       неудача CreateOffset → исходная Line + warning (без удлинения? → см. ниже)
       удлинить offsetLine на ±extension вдоль Direction (оба конца)
  → DrawLines(чёрный)
HangLines — без изменений (красные оси)
```

### Удлинение

- После успешного `CreateOffset`: `start' = start - dir * e`, `end' = end + dir * e`, где `e = MmToFoot(150)`, `dir` — единичный `Direction` линии.
- Аналог смысла `RoomOffsetLineBuilder.ExtendAlong`, но для Revit `Line` (не AlongMin/AlongMax).
- Fallback без офсета (исходная ось): **тоже удлинять** — иначе debug-линия короче соседей без причины.

### Не делается

- `OrderContiguousComponents` / `CurveLoop` для знака
- `TrimCorners` / пересечение соседних offset-линий
- отказ офсета всего компонента, если упала одна сторона

### Пороги

| Константа | Значение | Назначение |
|-----------|----------|------------|
| `PerimeterOffsetMm` | 1000 мм | параллельный offset наружу |
| `PerimeterOffsetLineExtensionMm` | 150 мм | удлинение с каждого конца после offset |

- mm→foot: в `PerimeterContourOffset`.
- `EndpointGapMm` для этого шага **не нужен**.

## Компоненты

| Файл | Роль |
|------|------|
| `DimensionThresholds.cs` | `PerimeterOffsetLineExtensionMm = 150` |
| `PerimeterContourOffset.cs` | per-line `CreateOffset` + знак по центроиду + удлинение |
| `PerimeterDimensionService.cs` | перед Draw: `Apply` (контракт без изменений) |
| `Docs/AutoDimension.md`, `AGENTS.md` | шаг 1c |

## Не меняется

- `PerimeterContour`, flood, rooms, красные hang, число `PerimeterOffsetMm`.
- `PlanarMath.OrderContiguousComponents` остаётся в GeometryUtils; шаг 1c его больше не вызывает.

## Риски

- На углах offset-отрезки не сходятся; удлинение усиливает нахлёст — ожидаемо для debug.
- Центроид на вогнутом плане может дать «внутрь» на шпорах — приемлемо.
- `CreateOffset` / `CreateBound` на коротких сторонах — ShortCurveTolerance → warning + fallback.

## Вне scope

- Офсет от фасадной грани (полутолщина + 1000).
- Реальные Dimension (только debug DetailLine).
- Офсет красных hang.
- Восстановление стыковки углов.

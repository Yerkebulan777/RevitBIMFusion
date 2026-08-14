# Авторазмеры — алгоритм

Ribbon Auto Dimension → `AutoDimensionCommand` → `PlanDimensionCoordinator.Execute`.
Только активный `ViewPlan` (Floor Plan, `Discipline` Architectural, ориентация Project North) + `GenLevel`.
Оси Grid не участвуют, кроме шага 6.1 (удлинение победителя hole-пары).

Результат — отладочные `DetailLine` периметра и помещений (выделение периметральных элементов в Revit не выполняется).

| | |
|---|---|
| Лог | `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; файл создаётся только при запуске команды на активном плане этажа) |
| Пороги | [`DimensionThresholds.cs`](../AutoDimensionModule/Core/DimensionThresholds.cs) |
| Модули | [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md) |

## Карта стадий (полный конвейер)

Один счётчик стадий 1–7: **номер стадии = номер стиля линии** (`01 DIM …`…`07 DIM Final`).
Стадия 1 — периметр (свой конвейер, подшаги 1–4 в его документе), стадии 2–7 — помещения.

| Стадия | Стиль | Цель | Документ |
|---|---|---|---|
| 1 | `01 DIM Perim` | Периметр: сбор элементов → flood-поиск наружного контура → debug-контур → Room Bounding | [`AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md) |
| 2 | `02 DIM Finish` | finish-контур помещения (IFC), привязка ElementId, вес грани, построение линий | [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md) |
| 3 | `03 DIM Merge` | Локальный жадный merge внутри комнаты + закрытие угла Г | `AutoDimension-Rooms.md` |
| 4 | `04 DIM Offset` | Табличный offset внутрь помещения | `AutoDimension-Rooms.md` |
| 5 | `05 DIM CrossMerge` | Снимок offset (межкомнатного merge нет) | `AutoDimension-Rooms.md` |
| 6 | `06 DIM Cull` | Hole-пары → отсев дублей shared-стены и вложенных встречных | `AutoDimension-Rooms.md` |
| 7 | `07 DIM Final` | Отсев по длине/весу + дотягивание до стены | `AutoDimension-Rooms.md` |

Каждый стиль отвечает ровно за одну операцию конвейера — включив в ВГ (Категории аннотаций → Линии)
только нужную подкатегорию, видно состояние ровно до/после этой стадии, без скрытого отсева с других стадий.

## Документы по алгоритмам

| Документ | Содержание |
|----------|-----------|
| [`AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md) | Стадия 1: сбор элементов, flood-fill периметр, debug-контур (чёрные/красные линии), Room Bounding |
| [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md) | Стадии 2–7: finish-контур + ElementId + вес, finish-линии, локальный merge, offset, снимок, hole-пары и отсев дублей, отсев по длине/весу + дотягивание, отрисовка |

## Фазы транзакций

`PlanDimensionCoordinator.Execute`:

- Вне основной TX: `ClearRoomPolygonCache` → стадия 1 (1.1 сбор → 1.2 периметр) → 1.4 (Room Bounding, отдельная Commit-TX) → стадии помещений 2 → 3 → 4 → 5 → 6 → 7.
- Одна основная TX: снятие debug-линий прошлого запуска → попытка удалить пользовательские стили линий → `Ensure` `01`…`07` → отладочный контур периметра (1.3) → отрисовка помещений (стадии 2–7).
- После TX: итог `== Итог: периметр {N}, комнаты {M} ==` и DBG-сводка `RoomSide` — выделение в Revit не выполняется.
- Периметр пуст после стадии 1.2 → `Failure`, помещения не считаются.

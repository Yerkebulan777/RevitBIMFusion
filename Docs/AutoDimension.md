# Авторазмеры — алгоритм

Ribbon Auto Dimension → `AutoDimensionCommand` → `PlanDimensionCoordinator.Execute`.
Только активный `ViewPlan` (Floor Plan, `Discipline` Architectural, ориентация Project North) + `GenLevel`.
Оси Grid не участвуют, кроме дотяга `RoomHole` (шаги 3 и 7).

Результат — отладочные `DetailLine` периметра и помещений и линейные размеры типа `RevitBIMFusion DIM` по `DimensionElementIds` (выделение периметральных элементов в Revit не выполняется).

| | |
|---|---|
| Лог | `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; файл создаётся только при запуске команды на активном плане этажа) |
| Пороги | [`DimensionThresholds.cs`](../AutoDimensionModule/Core/DimensionThresholds.cs) (мм), [`RoomLineAngleTolerance.cs`](../AutoDimensionModule/Services/RoomLineAngleTolerance.cs) (0.5° merge-пары) |
| Модули | [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md) |

## Карта стадий (полный конвейер)

Один счётчик стадий **1 / 2 / 3 / 6 / 7**: **номер стадии = номер стиля линии** (`01 DIM Perim` … `07 DIM Finish`),
нумерация = порядок выполнения. 04 и 05 сняты (offset + дотяг живут на 03).
Стадия 1 — периметр (свой конвейер, подшаги 1–3 в его документе), стадии 2 / 3 / 6 / 7 — помещения.
Шаг 3 — табличный offset + дотяг до стен + отсев; шаг 7 — финал
(hole-пары + фильтр + уникальные Id, `07 DIM Finish`; красные штрихи нормалей — элемент-оверрайд
того же стиля). Промежуточные 02 / 03 / 06 скрыты в ВГ вида по умолчанию (включаются вручную).
Прежние имена
(`03 DIM Merge`, `04 DIM Offset`, `05 DIM Extend`, `07 DIM Final`, `07 DIM Cull`, `07 DIM Normal`, `08 DIM Final`…) — легаси, снимаются при запуске.

| Стадия | Стиль | Цель | Документ |
|---|---|---|---|
| 1 | `01 DIM Perim` | Периметр: сбор элементов → flood-поиск наружного контура → debug-контур | [`AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md) |
| 2 | `02 DIM Finish` | finish-контур помещения (IFC), привязка ElementId, вес грани, коллинеарные разрывы, локальный merge | [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md) |
| 3 | `03 DIM Offset` | Табличный offset внутрь + отсев по длине/весу + дотягивание до стены (перпендикуляр 0.5°; до общего merge) | `AutoDimension-Rooms.md` |
| 6 | `06 DIM CrossMerge` | Общий greedy merge всех линий (комната не важна; угол пары 0.5°; после дотяга/отсева шага 3) | `AutoDimension-Rooms.md` |
| 7 | `07 DIM Finish` | Hole-пары → отсев дублей shared-стены и вложенных встречных (параллель 0.5°) → уникальные Id — финал | `AutoDimension-Rooms.md` |

Каждый стиль — снимок после своей стадии: включив в ВГ (Категории аннотаций → Линии)
только нужную подкатегорию, видно состояние ровно после этой стадии, без скрытого отсева с других стадий.

## Документы по алгоритмам

| Документ | Содержание |
|----------|-----------|
| [`AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md) | Стадия 1: сбор элементов, flood-fill периметр, debug-контур (чёрные/красные линии) + Id элементов вдоль сторон |
| [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md) | Стадии 2 / 3 / 6 / 7: временный Room Bounding (`TransactionGroup` + Commit + откат группы), finish-контур + ElementId + вес + локальный merge, offset + дотягивание + отсев по длине/весу, общий merge, hole-пары и отсев дублей (финал), отрисовка |

## Фазы транзакций

`PlanDimensionCoordinator.Execute`:

- Стадия 1 вне TX отрисовки: `ClearRoomPolygonCache` → 1.1 сбор с откатом вида → 1.2 периметр в памяти.
- Временный RB: `TransactionGroup` → TX `Temp room bounding` (`RoomBoundingFilter.Apply` + **Commit**, авто-regen помещений) → стадии 2 / 3 / 6 / 7 в памяти → **RollBack группы**. Явный `Document.Regenerate` не нужен.
- TX отрисовки: снятие debug-линий → стили `01`/`02`/`03`/`06`/`07` → контур периметра (1.3) и стадии помещений → **Commit**. Один Undo.
- После неё — итог `== Result: perimeter {Perimeter}, rooms {Room} ==` и DBG-сводка `RoomSide`.
- Периметр пуст после стадии 1.2 → `Failure`, помещения не считаются.

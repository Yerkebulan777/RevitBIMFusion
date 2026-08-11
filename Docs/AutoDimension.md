# Авторазмеры — оглавление

Ribbon **Auto Dimension** → `AutoDimensionCommand` → `AutoDimensiondHandler` → `PlanDimensionCoordinator.Execute`.
Только **активный** `ViewPlan` (Floor Plan, `Discipline` Architectural, ориентация **Project North**) + `GenLevel`. Оси Grid **не участвуют**.

**Результат:** отладочные `DetailLine` периметра и помещений (выделение периметральных элементов в Revit не выполняется).

| | |
|---|---|
| Лог | `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; файл создаётся только при запуске команды на активном плане этажа) |
| Пороги | [`DimensionThresholds.cs`](../AutoDimensionModule/Core/DimensionThresholds.cs) |
| Модули | [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md) |

## Документы по алгоритмам

| Документ | Содержание |
|----------|-----------|
| [`AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md) | **Шаги 1–4.** Сбор элементов, flood-fill периметр, отладочный контур (чёрные/красные линии), Room Bounding |
| [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md) | **Шаги 5–10.** Помещения на уровне, IFC finish-контур + привязка ElementId + вес, offset внутрь, двухэтапный жадный merge: сначала внутри Room.Id, затем между помещениями без отсева между стадиями, отсев по весу/shared, дотягивание концов, отрисовка |

## Карта шагов (полный конвейер)

```mermaid
flowchart TB
  S1[1 CollectViewElements] --> S2[2 PerimeterElementFinder]
  S2 --> S3[3 PerimeterDimensionService]
  S2 --> S4[4 RoomBoundingFilter]
  S4 --> S5[5 GetRoomsOnLevel]
  S5 --> S6[6 Collect: IFC-контур + ElementId + тесселляция]
  S6 --> S8[8 RoomOffsetLineBuilder]
  S8 --> S9[9 RoomLineMerger: внутри Room.Id, затем между помещениями + RoomBoundaryFilter.Apply]
  S9 --> S95[9.5 RoomLineWallExtender]
  S95 --> S10[10 RemovePreviousDebugLines + RoomDimensionService]
  S3 --> TX[Transaction]
  S10 --> TX
  TX --> LOG[После TX: итог + RoomSide]
```

**Фазы транзакций** (`PlanDimensionCoordinator.Execute`):
- Вне основной TX: `ClearRoomPolygonCache` → **1 → 2** (периметр) → **4** (Room Bounding — отдельная Commit-TX) → **5 → 6** (`Collect`: сбор граней → offset **8** → жадный merge **9** сначала внутри `Room.Id`, затем между помещениями без отсева между стадиями → отсев) → **9.5** (дотягивание концов).
- Одна основная TX: снятие debug-линий прошлого запуска → отладочный контур **3** → отрисовка помещений **10**.
- После TX: итог `== Итог: периметр {N}, комнаты {M} ==` и сводка `RoomSide: winding=…, polygon=…, polygonMiss=…, GetRoomAtPoint=…, fail=…` — выделение в Revit не выполняется.
- Периметр пуст после шага 2 → `Failure`, комнаты не считаются.

# Авторазмеры — оглавление

Ribbon **Auto Dimension** → `AutoDimensionCommand` → `AutoDimensiondHandler` → `PlanDimensionCoordinator.Execute`.
Только **активный** `ViewPlan` (Floor Plan, `Discipline` Architectural, ориентация **Project North**) + `GenLevel`. Оси Grid **не участвуют**, кроме шага **9.2** (удлинение победителя hole-пары).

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
| [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md) | **Шаги 5–10.** Помещения на уровне, IFC finish-контур + привязка ElementId + вес, отсев IFC-кривых < 50 мм (`ApproximateLength`), finish-линии → двухэтапный жадный merge → табличный offset внутрь → hole-пары **9.2** → отсев по длине (`RoomHole`/`Insulation`/`Wall` минимум 100 мм; `Finish` 150 / `Auxiliary` 1500 / `Invisible` 5000) + shared/вложенные, дотягивание концов, отрисовка |

## Карта шагов (полный конвейер)

```mermaid
flowchart TB
  S1[1 CollectViewElements] --> S2[2 PerimeterElementFinder]
  S2 --> S3[3 PerimeterDimensionService]
  S2 --> S4[4 RoomBoundingFilter]
  S4 --> S5[5 GetRoomsOnLevel]
  S5 --> S6[6 Collect: IFC-контур + ElementId + тесселляция, отсев кривых < 50 мм]
  S6 --> S8[8 RoomLineMerger: finish-линии, внутри Room.Id, затем между помещениями]
  S8 --> S91[9.1 RoomOffsetLineBuilder.ApplyOffset]
  S91 --> S92[9.2 RoomHolePairResolver]
  S92 --> S93[9.3–9.4a RoomBoundaryFilter.Apply]
  S93 --> S95[9.5 RoomLineWallExtender]
  S95 --> S10[10 RemovePreviousDebugLines + RoomDimensionService]
  S3 --> TX[Transaction]
  S10 --> TX
  TX --> LOG[После TX: итог + RoomSide]
```

**Фазы транзакций** (`PlanDimensionCoordinator.Execute`):
- Вне основной TX: `ClearRoomPolygonCache` → **1 → 2** (периметр) → **4** (Room Bounding — отдельная Commit-TX) → **5 → 6** (`Collect`: сбор граней → finish-линии → жадный merge **8** → offset **9.1** → hole-пары **9.2** → отсев **9.3–9.4a**) → **9.5** (дотягивание концов).
- Одна основная TX: снятие debug-линий прошлого запуска → отладочный контур **3** → отрисовка помещений **10**.
- После TX: итог `== Итог: периметр {N}, комнаты {M} ==` и DBG-сводка `RoomSide: …` — выделение в Revit не выполняется.
- Периметр пуст после шага 2 → `Failure`, комнаты не считаются.

# GLOSSARY — доменный словарь

Один термин — одно значение. Алгоритмы — [`Docs/`](Docs), архитектура — [`Architecture.md`](Docs/Architecture.md).

## AutoDIM

| Термин                                     | Значение                                                                                                                                                             |
| ------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Perimeter**                              | Наружная оболочка здания: flood-сетка → наружная грань → отступ. [`AutoDimension-Perimeter.md`](Docs/AutoDimension-Perimeter.md)                                     |
| **Room boundary** / `RoomBoundaryPipeline` | Finish-контур помещения → этапы 04–10 → общая склейка 11 → привязка Id → отбор 12. [`AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md)                           |
| **`DimLine`**                              | Линия плана: ось, `ShiftNormal`, `PerpOffset`, помещения, хорды и Id. Без помещений — периметр. [`AutoDimension-Model.md`](Docs/AutoDimension-Model.md)              |
| **`ShiftNormal`**                          | Единичная нормаль сдвига: у помещения — в комнату, у периметра — наружу.                                                                                             |
| **`PerpOffset`**                           | Положение оси вдоль `ShiftNormal`; больше — дальше от грани.                                                                                                         |
| **Вес грани**                              | Приоритет опоры: `Insulation` → `RoomHole` → `Brickwork` → `Auxiliary` → `Invisible`. [`AutoDimension-Model.md`](Docs/AutoDimension-Model.md#вес-грани)              |
| **`TraceId`**                              | Номер линии по порядку создания: периметр → помещения от больших к малым → склейки. Меньший номер решает ничьи.                                                      |
| **Цепочка**                                | Набор граней одной `DimLine`, который становится одним размером Revit. _Не путать_: «линия» — это `DimLine` до этапа 14.                                             |
| **Размер**                                 | Созданный объект Revit `Dimension`. _Не говорить_ «размер» о цепочке или сегменте.                                                                                   |
| **Сегмент**                                | Звено цепочки между двумя соседними гранями, включая оси Grid. Габарит `a–c` поверх грани `b` — другой сегмент, чем `a–b` и `b–c`.                                   |
| **Дубль**                                  | Сегмент между дублирующими гранями, измеренный в двух цепочках; в отдельных случаях — сама грань (какие — не уточнено). Общая крайняя грань двух цепочек — не дубль. |
| **`DimLineScore`**                         | Десять коэффициентов одной линии; `Total` — сумма девяти минус `Crowding`, считается на `Score`. [`Счёт`](Docs/AutoDimension-Model.md#счёт-dimlinescore)             |
| **`DimPairScore`**                         | Восемь коэффициентов исходной пары для склейки 11; на линию не записывается.                                                                                         |
| **`DimLineContext`**                       | Замер линии на прогон: стены, вес, зазоры и `Score`; `Fresh` пересчитывает.                                                                                          |
| **Склейка**                                | Объединение двух параллельных линий; вид `nest` / `merge` / `join`. [`AutoDimension-Merging.md`](Docs/AutoDimension-Merging.md)                                      |
| **`ReferenceLedger`**                      | Назначение общих граней одной цепочке до `NewDimension`. [`Отбор общей грани`](Docs/AutoDimension-Rooms.md#отбор-общей-грани)                                        |
| **Text layout**                            | Snapshot → greedy-поиск слота → Apply; рамка — адаптивный эталон текста. [`AutoDimension-TextLayout.md`](Docs/AutoDimension-TextLayout.md)                           |
| **Размещение линий (13)**                  | Экспериментальный поиск сдвига цепочек за флагом `PlanningEnabled`. _Не говорить_ «план осей». [`AutoDimension-Planning.md`](Docs/AutoDimension-Planning.md)         |

## Foundation

- **Plan XYZ** — координаты на Cut Plane (`LevelHelper.GetCutPlaneElevation`); направления XY (`Z = 0`).
- **Adapter** — тонкая Revit-обёртка над чистой логикой. Один адаптер — гипотетический шов, два — реальный.
- **Frozen zone** — [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md).

# Авторазмеры — алгоритм

Ribbon Auto Dimension → диалог типов размеров → `AutoDimensionCommand` → `PlanDimensionCoordinator.Execute`.
Только активный `ViewPlan` (Floor Plan, `Discipline` Architectural, ориентация Project North) + `GenLevel`.
Оси Grid не участвуют, кроме дотяга `RoomHole` (шаги 3 и 7).

Перед конвейером — WPF-диалог: пользователь выбирает существующие линейные типы документа отдельно для горизонтальных и вертикальных размеров. Тип `RevitBIMFusion DIM` больше не создаётся. Настройки пишутся в `%USERPROFILE%\Documents\RevitBIMFusion\AutoDimension\PlanDimensionSettings.xml`. Отмена диалога — `Result.Cancelled`, конвейер не запускается.

Результат — линейные размеры выбранных типов по `DimensionElementIds` и тонкие debug-`DetailLine` итога (offset-периметр `01 DIM Perim` и финал помещений `07 DIM Finish`, вес `PlanDebugLineHelper.ThinWeight` = 1). Промежуточные стадии не рисуются (прошлые debug-линии снимаются). Тексты новых цепочек раскладывает `DimensionTextLayoutSession`: один общий эталон `000` (максимум ширины, высоты и отступов двух выбранных типов) задаёт порог короткий/длинный и поперечный шаг «ёлочки»; `TryPlace` first-fit по таблице кандидатов (origin, 3 шага вдоль, ёлочка `[1,-2,3,-4,5]`; концевые без поперечных); боковой отступ — `(группа − ранг) × модуль` без потолка; ограничивается только модуль `AlongShiftModule` = `min((ширина эталона + средняя длина сегментов) / 4, ширина эталона)`; размер принятого Outline — DBG `dimensions text outline: sample {Sample}, width {WidthMm} mm, height {HeightMm} mm, clearance {ClearanceMm} mm`; препятствия — видимые колонны, стены со строгой параллелью или перпендикуляром размерной линии, существующие тексты вида и успешно установленные новые Outline; грубый отбор — 1500 мм вдоль линии и 3000 мм поперёк (тексты текущей цепочки всегда в коллизиях, даже вне области), точная коллизия по Outline; короткие группы — от краёв к центру, периметр наружу / комнаты внутрь. Нет места или запись `TextPosition` не удалась — `ResetTextPosition()`, предупреждение `dimensions text no-space: dimension {DimensionId}, segment {SegmentIndex}, parallel {ParallelAttempts}, perpendicular {PerpendicularAttempts}`, Outline не резервируется. **Критично:** до записи `TextPosition` вне кривой — `DIM_LEADER = 1` и `HasLeader = true` (R19: свойства `HasLeader` в API нет, только `DIM_LEADER = 1`), иначе Revit вернёт текст на размерную линию. После Commit на виде выделяются элементы offset-сторон периметра (`DimensionElementIds`). Горизонтальный тип — если `|Direction.X| ≥ |Direction.Y|` (ось X плана при Project North), иначе вертикальный. Повторный запуск не удаляет и не скрывает предыдущие размеры.

| | |
|---|---|
| Лог | `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; файл создаётся только при запуске команды на активном плане этажа) |
| Пороги | [`DimensionThresholds.cs`](../AutoDimensionModule/Core/DimensionThresholds.cs) (мм), [`VectorHelper`](../RevitUtils/Helpers/VectorHelper.cs) (`IsParallel` / `IsPerpendicular` / `AreCoDirectional`, 1e-9 как `XYZ.IsAlmostEqualTo`) |
| Модули | [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md) |

## Карта стадий (полный конвейер)

Один счётчик стадий **1 / 2 / 3 / 6 / 7** (нумерация = порядок выполнения; 04 и 05 сняты, offset + дотяг живут на 03).
Стадия 1 — периметр (свой конвейер, подшаги 1–3 в его документе), стадии 2 / 3 / 6 / 7 — помещения.
Шаг 3 — табличный offset + дотяг до стен; шаг 7 — финал
(hole-пары + фильтр дублей + длина/вес + уникальные Id). Имена стилей `01 DIM Perim` … `07 DIM Finish` —
ярлыки стадий; на виде рисуются только итоговые `01` и `07` (вес 1), прошлые линии снимаются при запуске.

| Стадия | Стиль | Цель | Документ |
|---|---|---|---|
| 1 | `01 DIM Perim` | Периметр: сбор элементов → flood-поиск наружного контура → offset-контур | [`AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md) |
| 2 | `02 DIM Finish` | finish-контур помещения (IFC), привязка ElementId, вес грани, коллинеарные разрывы, локальный merge | [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md) |
| 3 | `03 DIM Offset` | Табличный offset внутрь + дотягивание до стены (перпендикуляр `VectorHelper` 1e-9; до общего merge) | `AutoDimension-Rooms.md` |
| 6 | `06 DIM CrossMerge` | Общий greedy merge всех линий (комната не важна; угол пары `VectorHelper` 1e-9; после дотяга шага 3) | `AutoDimension-Rooms.md` |
| 7 | `07 DIM Finish` | Hole-пары → отсев дублей shared-стены и вложенных встречных (параллель `VectorHelper` 1e-9) → длина/вес → уникальные Id — финал | `AutoDimension-Rooms.md` |

Каждый номер — стадия конвейера. На виде — тонкий снимок только итога (`01` + `07`).

## Документы по алгоритмам

| Документ | Содержание |
|----------|-----------|
| [`AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md) | Стадия 1: сбор элементов, flood-fill периметр, offset-контур + Id элементов вдоль сторон |
| [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md) | Стадии 2 / 3 / 6 / 7: Room Bounding on (`Apply` + Commit, без отката), finish-контур + ElementId + вес + локальный merge, offset + дотягивание, общий merge, hole-пары, отсев дублей и длины/веса (финал) |

## Фазы транзакций

`PlanDimensionCoordinator.Execute`:

- Диалог типов размеров (вне TX): существующие линейные типы документа, отдельно горизонталь и вертикаль; отмена — без конвейера.
- Стадия 1 вне TX размеров: `ClearRoomPolygonCache` → 1.1 сбор с откатом вида → 1.2 периметр в памяти → 1.3 offset-контур (`BuildPerimeterOffsetLines`).
- TX `Room Bounding`: `RoomBoundingFilter.Apply` + **Commit** (авто-regen помещений; on у видимых ≥ 100 мм и утеплителя остаётся). Стадии 2 / 3 / 6 / 7 в памяти. Явный `Document.Regenerate` не нужен.
- TX размеров: снятие прошлых debug-линий → тонкие `DetailLine` итога (`DrawFinalDebugLines`, вес 1) → размеры (порядок цепочек считает чистый `DimensionPlacer.Plan`: периметр → внутренние горизонтальные → внутренние вертикальные, внутри группы по длине — длинные первыми; создание + сдвиг текста — `DimensionCreator` → `PlanLineDimensioner.TryCreate` (линия +`DimensionLineOverhangMm` 50 мм с каждого конца; до граней из Id остаются стены `OST_Walls` и колонны `OST_StructuralColumns` с `LevelId` = `view.GenLevel`; грань → reference, только если её Z пересекает view range (`TopClipPlane`…`ViewDepthPlane`); Along/Crossing `VectorHelper` 1e-9; поперечные и продольные стены — грани с нормалью вдоль размерной линии (`HostObjectUtils.GetSideFaces`, иначе solid); грани за пределами заданной линии отсекаются по центру грани, overhang на набор ссылок не влияет; параллельные грани стен с Δalong ≤ `NearbyParallelFaceMm` (25 мм) схлопываются (`DimensionFacePick`: тоньше, при равной толщине — длиннее); пропуск — `dimensions skip:`; не стены — `dimensions category-skip:`; стены не этажа плана — `dimensions level-skip:`) → **Commit**. Undo размеров не снимает RB on. Стадии 02/03/06 и hang не рисуются. Повторный запуск не удаляет и не скрывает предыдущие размеры.
- После Commit — `Selection.SetElementIds` по `DimensionElementIds` offset-сторон периметра; итог `== Result: perimeter {Perimeter}, rooms {Room} ==` и DBG-сводка `RoomSide`.
- Периметр пуст после стадии 1.2 → `Failure`, помещения не считаются.

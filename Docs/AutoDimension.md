# Авторазмеры — алгоритм

Ribbon Auto Dimension → диалог типов размеров → `AutoDimensionCommand` → `PlanDimensionCoordinator.Execute`.
Только активный `ViewPlan` (Floor Plan, `Discipline` Architectural, ориентация Project North) + `GenLevel`.
Оси Grid не участвуют, кроме дотяга `RoomHole` (шаги 3 и 7).

Перед конвейером — WPF-диалог: пользователь выбирает существующие линейные типы документа отдельно для горизонтальных и вертикальных размеров. Тип `RevitBIMFusion DIM` больше не создаётся. Настройки пишутся в `%USERPROFILE%\Documents\RevitBIMFusion\AutoDimension\PlanDimensionSettings.xml`. Отмена диалога — `Result.Cancelled`, конвейер не запускается.

Результат — линейные размеры выбранных типов по `DimensionElementIds` и тонкие debug-`DetailLine` (группы коротких `09 DIM Short` красный и длинные `10 DIM Long` синий вдоль `dimension.Curve`, синий контур глифа locked `08 DIM Text`, зелёный прямоугольник Outline новых текстов `11 DIM Place`, вес `PlanDebugLineHelper.ThinWeight` = 1). Промежуточные стадии и offset-линии 01/07 не рисуются (прошлые debug-линии снимаются). Тексты новых цепочек раскладывает `DimensionTextLayoutSession`: один общий эталон `000` (максимум ширины, высоты и отступов двух выбранных типов) задаёт порог короткий/длинный и поперечный шаг «ёлочки»; `TryPlace` first-fit по таблице кандидатов (origin, 3 шага вдоль, ёлочка `[1,-2,3,-4,5]`; концевые без поперечных); боковой отступ — `(группа − ранг) × модуль` без потолка; ограничивается только модуль `AlongShiftModule` = `min((ширина эталона + средняя длина сегментов) / 4, ширина эталона)`; размер принятого Outline — DBG `dimensions text outline: sample {Sample}, width {WidthMm} mm, height {HeightMm} mm, clearance {ClearanceMm} mm`; препятствия — видимые колонны, стены со строгой параллелью или перпендикуляром размерной линии, Outline заблокированных линейных и успешно установленные новые Outline; грубый отбор — 1500 мм вдоль линии и 3000 мм поперёк (тексты текущей цепочки всегда в коллизиях, даже вне области), точная коллизия по Outline; тексты — длинные сегменты по длине убыванию, затем короткие группы по сумме длин возрастанию, внутри группы от краёв к центру; периметр наружу / комнаты внутрь. Нет места или запись `TextPosition` не удалась — `ResetTextPosition()`, предупреждение `dimensions text no-space: dimension {DimensionId}, segment {SegmentIndex}, parallel {ParallelAttempts}, perpendicular {PerpendicularAttempts}`, Outline не резервируется. **Критично (Revit API):** глиф locked — `TextPosition`, выноска до записи — раздел ниже. После Commit на виде выделяются элементы offset-сторон периметра (`DimensionElementIds`). Горизонтальный тип — если `|Direction.X| ≥ |Direction.Y|` (ось X плана при Project North), иначе вертикальный. Повторный запуск удаляет видимые линейные размеры без `IsLocked` и без большинства референсов Grid; осевые и заблокированные не трогает. Угловые, радиальные и спот не трогает.

| | |
|---|---|
| Лог | `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; файл создаётся только при запуске команды на активном плане этажа) |
| Пороги | [`DimensionThresholds.cs`](../AutoDimensionModule/Core/DimensionThresholds.cs) (мм), [`VectorHelper`](../RevitUtils/Helpers/VectorHelper.cs) (`IsParallel` / `IsPerpendicular` / `AreCoDirectional`, 1e-9 как `XYZ.IsAlmostEqualTo`) |
| Модули | [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md) |

## Критично: Revit API раскладки текста

Код не кеширует и не сужает эти вызовы: оба — контракт API, не деталь реализации.

**Заблокированные тексты (`ExistingLinearDimensionCleaner`).** До `NewDimension` коллектор вида собирает `Dimension`; `ExistingLinearDimensionPolicy.Decide` — `IsLocked` или референсов Grid ≥ остальных (и хотя бы одна ось) — не трогать; остальные линейные — `Delete` (член группы не удаляем). В общую коллекцию коллизий идут только глифы **заблокированных**: API не отдаёт drag-point иначе как `Dimension.TextPosition` / `DimensionSegment.TextPosition` (bbox кривой ≠ глиф). Осевые без lock на виде остаются, в коллизии не входят. У цепочки `Dimension.TextPosition` и `Dimension.IsLocked` недоступны (`InvalidOperationException`, в т.ч. equality / ordinate / spot slope) — тексты читаются с сегментов, lock cleaner считает `false` (иначе повторный запуск не удалит прошлые цепочки; Grid≥прочих и группа по-прежнему Keep). `IsTextPositionAdjustable()` (с 2015) есть только у `Dimension`, не у `DimensionSegment`; на части линейных размеров всё равно бросает — `try/catch` вокруг getter остаётся. Фильтр locked-глифов по bbox кривой или по окну 1500/3000 мм на этапе сбора нельзя: текст могли утащить.

**Выноска до `TextPosition` (`EnableOffLineText` на каждый off-line сегмент).** Пока выноска выключена, Revit проецирует `TextPosition` обратно на `dimension.Curve`. Порядок фиксирован: сначала `DIM_LEADER = 1` (тип, иначе экземпляр), затем `HasLeader = true` (свойства нет в API 2019 — только `DIM_LEADER`), затем позиция; не наоборот и не после. `HasLeader` — экземпляр; у многосегментной цепочки сеттер часто бросает — тогда держит только `DIM_LEADER` на типе. Повторять `Set(1)` на каждый off-line сегмент: вызов идемпотентен, а выноска должна быть включена **в момент** каждой записи. Не кешировать по `DimensionType.Id` и не оставлять одну `HasLeader` на цепочку. Не полагаться только на `HasLeader` (2020+): при `DIM_LEADER = 0` на типе выноска может остаться выключенной; R19 без `HasLeader` тогда не сдвинется.

## Карта стадий (полный конвейер)

Один счётчик стадий **1 / 2 / 3 / 6 / 7** (нумерация = порядок выполнения; 04 и 05 сняты, offset + дотяг живут на 03).
Стадия 1 — периметр (свой конвейер, подшаги 1–3 в его документе), стадии 2 / 3 / 6 / 7 — помещения.
Шаг 3 — табличный offset + дотяг до стен; шаг 7 — финал
(hole-пары + фильтр дублей + длина/вес + уникальные Id). Имена стилей `01 DIM Perim` … `07 DIM Finish` —
ярлыки стадий; на виде стадии 01–07 не рисуются, прошлые линии снимаются при запуске. После размеров:
`08 DIM Text` (locked), `09 DIM Short`, `10 DIM Long`, `11 DIM Place`.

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
| [`AutoDimension-TextLayout.md`](AutoDimension-TextLayout.md) | Раскладка размерного текста: точный стадийный конвейер (FIT-фиксация → интервальная раскраска пролётов min-cost flow → колонка лидеров), леммы, конфигурация, миграция |

## Фазы транзакций

`PlanDimensionCoordinator.Execute`:

- Диалог типов размеров (вне TX): существующие линейные типы документа, отдельно горизонталь и вертикаль; отмена — без конвейера.
- Стадия 1 вне TX размеров: `ClearRoomPolygonCache` → 1.1 сбор с откатом вида → 1.2 периметр в памяти → 1.3 offset-контур (`BuildPerimeterOffsetLines`).
- TX `Room Bounding`: `RoomBoundingFilter.Apply` + **Commit** (авто-regen помещений; on у видимых ≥ 100 мм и утеплителя остаётся). Стадии 2 / 3 / 6 / 7 в памяти. Явный `Document.Regenerate` не нужен.
- TX размеров: снятие прошлых debug-линий → `ExistingLinearDimensionCleaner.Apply` (линейные: Grid≥прочих или `IsLocked` оставить, иначе удалить; у цепочки `IsLocked` бросает — как unlocked; Outline locked в сеанс + синий контур `08 DIM Text`) → размеры (порядок цепочек считает чистый `DimensionPlacer.Plan`: периметр → внутренние горизонтальные → внутренние вертикальные, внутри группы по длине — длинные первыми; создание + сдвиг текста — `DimensionCreator` → `PlanLineDimensioner.TryCreate` (линия +`DimensionLineOverhangMm` 50 мм с каждого конца; до граней из Id остаются стены `OST_Walls` и колонны `OST_StructuralColumns` с `LevelId` = `view.GenLevel`; грань → reference, только если её Z пересекает view range (`TopClipPlane`…`ViewDepthPlane`); Along/Crossing `VectorHelper` 1e-9; поперечные и продольные стены — грани с нормалью вдоль размерной линии (`HostObjectUtils.GetSideFaces`, иначе solid); грани за пределами заданной линии отсекаются по центру грани, overhang на набор ссылок не влияет; параллельные грани стен с Δalong ≤ `NearbyParallelFaceMm` (25 мм) схлопываются (`DimensionFacePick`: тоньше, при равной толщине — длиннее); пропуск — `dimensions skip:`; не стены — `dimensions category-skip:`; стены не этажа плана — `dimensions level-skip:`; сразу после `TryCreate` — красные группы коротких `09 DIM Short` и синие длинные `10 DIM Long` вдоль `dimension.Curve`; после раскладки — зелёный Outline новых текстов `11 DIM Place`) → **Commit**. Undo размеров не снимает RB on. Стадии 01/02/03/06/07 и hang не рисуются. Повторный запуск удаляет незаблокированные линейные без большинства Grid.
- После Commit — `Selection.SetElementIds` по `DimensionElementIds` offset-сторон периметра; итог `== Result: perimeter {Perimeter}, rooms {Room} ==` и DBG-сводка `RoomSide`.
- Периметр пуст после стадии 1.2 → `Failure`, помещения не считаются.

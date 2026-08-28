# Авторазмеры — алгоритм

Ribbon Auto Dimension → диалог типов размеров → `AutoDimensionCommand` → `PlanDimensionCoordinator.Execute`.
Только активный `ViewPlan` (Floor Plan, `Discipline` Architectural, ориентация Project North) + `GenLevel`.
Сразу после этой проверки `Execute` один раз считает `cutZ = PlanSectionOutline.Elevation(view)` (секущая Cut Plane) и передаёт её в `PlanHostSnapshot.Collect` и debug Outline; повторно секущую не читают.
Оси Grid не участвуют, кроме дотяга `RoomHole` (шаги 3 и 7).

Перед конвейером — WPF-диалог: пользователь выбирает существующие линейные типы документа отдельно для горизонтальных и вертикальных размеров. Тип `RevitBIMFusion DIM` не создаётся. Настройки пишутся в `%USERPROFILE%\Documents\RevitBIMFusion\AutoDimension\PlanDimensionSettings.xml`. Отмена диалога — `Result.Cancelled`, конвейер не запускается.

Результат — линейные размеры выбранных типов по `DimensionElementIds` и тонкие debug-`DetailLine`: синий контур глифа locked (`08 DIM Text`), группы коротких (`09 DIM Short`, красный) и длинных (`10 DIM Long`, синий) вдоль `dimension.Curve`, зелёный прямоугольник Outline новых текстов (`11 DIM Place`), вес `PlanDebugLineHelper.ThinWeight` = 1. Промежуточные стадии и offset-линии 01/07 не рисуются (прошлые debug-линии снимаются). После Commit на виде выделяются элементы offset-сторон периметра (`DimensionElementIds`).

Раскладку текста новых цепочек делает `DimensionTextLayoutSession`, движок — по `TextLayout.Engine`:

- `Exact` (дефолт) — стадийный точный конвейер: [`AutoDimension-TextLayout.md`](AutoDimension-TextLayout.md).
- `FirstFit` (легаси, A/B и откат) — first-fit по таблице кандидатов (origin + 3 вдоль + ёлочка `[1,-2,3,-4,5]`, концевые без поперечных); порядок — длинные сегменты по убыванию, короткие группы по возрастанию, внутри группы от краёв к центру; отступ `(группа − ранг) × модуль`, модуль `AlongShiftModule` = `min((ширина эталона + средняя длина сегментов) / 4, ширина эталона)`. Детали — [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md) (`DimensionTextLayoutPlanner`).

Общее для обоих движков: эталон `000` (максимум ширины/высоты/отступов двух выбранных типов) задаёт порог короткий/длинный и поперечный шаг; размер принятого Outline — DBG `dimensions text outline: sample {Sample}, width {WidthMm} mm, height {HeightMm} mm, clearance {ClearanceMm} mm`; препятствия — видимые стены и колонны, если `Outline.Intersects` **и** ось строго параллельна или перпендикулярна размерной линии (`PlanHostObstaclePolicy.IncludesWall`; ось колонны — `LocationCurve` или `BasisX`/`BasisY`), Outline заблокированных линейных и успешно установленные новые Outline (тексты текущей цепочки — всегда в коллизиях); грубый отбор — 1500 мм вдоль линии и 3000 мм поперёк; цифра с цифрой — только Outline. Периметр наружу / комнаты внутрь. Нет места или запись `TextPosition` не удалась — `ResetTextPosition()`, WRN `dimensions text no-space: dimension {DimensionId}, segment {SegmentIndex}, parallel {ParallelAttempts}, perpendicular {PerpendicularAttempts}`, Outline не резервируется.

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
| [`AutoDimension-TextLayout.md`](AutoDimension-TextLayout.md) | Раскладка размерного текста: Exact (FIT на линии → ряды коротких → колонка выносок) и легаси FirstFit; конфигурация XML |

## Фазы транзакций

`PlanDimensionCoordinator.Execute`:

- `cutZ = PlanSectionOutline.Elevation(view)` (секущая Cut Plane), сразу после того как handler подтвердил Floor Plan.
- Диалог типов размеров (вне TX): существующие линейные типы документа, отдельно горизонталь и вертикаль; отмена — без конвейера.
- Стадия 1 вне TX размеров: `ClearRoomPolygonCache` → 1.1 сбор с откатом вида → 1.2 периметр в памяти → 1.3 offset-контур (`BuildPerimeterOffsetLines`). Детали — [`AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md).
- TX `Room Bounding`: `RoomBoundingFilter.Apply` + **Commit** (авто-regen помещений; on у видимых ≥ 100 мм и утеплителя остаётся). Стадии 2 / 3 / 6 / 7 — в памяти. Явный `Document.Regenerate` не нужен. Детали — [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md).
- TX размеров: снятие прошлых debug-линий → `ExistingLinearDimensionCleaner.Apply` (линейные: Grid≥прочих или `IsLocked` оставить, иначе удалить; у цепочки `IsLocked` бросает — как unlocked; Outline locked в сеанс + синий контур `08 DIM Text`) → размеры в порядке чистого `DimensionPlacer.Plan` (периметр → внутренние горизонтальные → внутренние вертикальные, внутри группы по длине — длинные первыми; создание + раскладка текста — `DimensionCreator` → «Создание размера» ниже) → **Commit**. Undo размеров не снимает RB on. Повторный запуск удаляет незаблокированные линейные без большинства Grid; осевые, угловые, радиальные, спот и заблокированные не трогает.
- После Commit — `Selection.SetElementIds` по `DimensionElementIds` offset-сторон периметра; итог `== Result: perimeter {Perimeter}, rooms {Room} ==` и DBG-сводка `RoomSide`.
- Периметр пуст после стадии 1.2 → `Failure`, помещения не считаются.

## Создание размера (`PlanLineDimensioner.TryCreate`)

Единый контракт для периметра и помещений; точки вызова — шаг 8 [`AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md) и шаг 7 [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md).

- Вход: линия (offset-сторона периметра или финальная `RoomLine`), `DimensionElementIds`, тип размера из `PlanDimensionOptions.ForDirection`. Горизонтальный — если `|Direction.X| ≥ |Direction.Y|` (ось X плана при Project North), иначе вертикальный.
- До `NewDimension` линия удлиняется на `DimensionLineOverhangMm` (50 мм) с каждого конца; отсев ссылок — по линии **до** выноса (overhang на набор ссылок не влияет).
- До сбора граней из Id остаются стены (`OST_Walls`) и колонны (`OST_StructuralColumns`) с `LevelId` = `view.GenLevel`; прочие категории и элементы других этажей пропускаются.
- Грань → reference, только если её Z пересекает view range (`TopClipPlane`…`ViewDepthPlane`); грани за пределами заданной линии отсекаются (центр грани, не `PlanarFace.Origin`, проекция на ось, до overhang).
- Стена вдоль или поперёк → только грани с нормалью вдоль размерной линии (`HostObjectUtils.GetSideFaces`, иначе solid). Along/Crossing — `LineDimensionWitness` (`VectorHelper` 1e-9). Cut-edge торцов не берутся.
- Параллельные грани стен с Δalong ≤ `NearbyParallelFaceMm` (25 мм) схлопываются в одну ссылку (`DimensionFacePick`: тоньше, при равной толщине — длиннее).
- Ссылок < 2 → пропуск: DBG `dimensions skip: {Reason}, refs {Refs}, faces {Faces}, edges {Edges}, ids {Ids}, miss {Miss}` (`no-ids` / `refs` / `create`); не стены/колонны — DBG `dimensions category-skip: {Ids}`; не этажа плана — DBG `dimensions level-skip: {Ids}`. Тип размера не создаётся.
- Сразу после `TryCreate` — debug-группы `09 DIM Short` / `10 DIM Long` вдоль `dimension.Curve`; после раскладки — зелёный `11 DIM Place`. Порядок записи текста и выноски — раздел «Критично» выше.

# Авторазмеры — алгоритм и оркестрация

Ribbon **Auto Dimension** → диалог выбора типов размеров → `AutoDimensionCommand` → `PlanDimensionCoordinator.Execute`.
Конвейер работает только на активном плане этажа (`ViewPlan`: Floor Plan, `Discipline` Architectural, ориентация Project North) с заданным `GenLevel`.

Перед запуском конвейера открывается WPF-диалог: пользователь выбирает существующие линейные типы документа отдельно для горизонтальных и вертикальных цепочек. Имена выбранных типов пишутся в `Documents/RevitBIMFusion/AutoDimension.xml` при смене пункта в комбобоксе и при Ок. При следующем открытии тип подставляется, если имя ещё есть в документе; иначе остаётся первый в списке. Ошибка чтения/записи XML диалог не блокирует. При отмене диалога команда завершается (`Result.Cancelled`), изменения в модель не вносятся.

После диалога `Execute` сохраняет параметры прогона в `PlanDimensionSettings` (`CutZ` = отметка секущей Cut Plane, типы H/V). После прогона (и при ошибке) `Clear` снимает ссылки на типы, чтобы не удерживать Revit-объекты до следующего запуска.

Результат выполнения:
- Размеры выбранных типов по найденным элементам помещений и периметра.
- В Debug-сборке — AABB эталона коллизий текста (`DetailLine` стиля `11 DIM Proxy`, вес 5). Прошлые debug-линии `11 DIM *` удаляются при новом запуске. В Release debug-геометрия не создаётся и прошлые debug-линии не сканируются.
- Выделение элементов наружного периметра на виде (`Selection.SetElementIds`).

Итог раскладки (`LabelApply.Summarize` → `ToDimensionResult`) остаётся честным: вид — `Succeeded` / `Partial` / abort. `DimensionResult.Partial` при этом `IsSuccess = true`: TX размеров закоммичена, команда ленты возвращает `Result.Succeeded`, без error report. `Result.Failed` — только `Failure`. `Result.Cancelled` — отмена диалога.

---

## Фазы конвейера и транзакции

Выполнение `PlanDimensionCoordinator.Execute` разбито на 4 фазы:

```
1. Диалог и параметры (вне TX)
   └── Выбор типов H/V, вычисление CutZ секущей плана

2. Контур периметра (своя временная TX с откатным RollBack)
   └── ViewHelper: сбор элементов (RollBack) → Finder (flood-fill) → OuterFace → Offset 1000 мм

3. Подготовка помещений (TX Room Bounding + Commit, только если есть стены с ещё выключенным RB)
   └── RoomBoundingFilter.CollectPending / Enable: включение Room Bounding у видимых стен ≥ 100 мм и утеплителей, если параметр ещё не 1
   └── Авто-регенерация помещений Revit (явный Document.Regenerate не требуется); пустой pending — без TX

4. Размеры (`TransactionGroup` + два TX)
   └── TX Create: Debug — снятие прошлых debug-линий `11 DIM *` → `DIM_LEADER = 1` на типах H/V → ExistingLinearDimensionPolicy → `CreateDimensionsInOrder` (пакет TryCreate, GeometryCache на прогон)
   └── Snapshot + `LabelBatchLayout` вне TX (документ не пишется)
   └── TX Apply: только запись смещённых `TextPosition` (явный `Document.Regenerate` не вызывается)
   └── `TransactionGroup.Assimilate` (сбой Apply откатывает Create)
   └── Выделение элементов периметра на виде
```

---

## Порядок размещения цепочек (`DimensionPlacement`)

Цепочки размеров размещаются последовательно, чтобы последующие учитывали занятое пространство предыдущих:
1. **Периметр** — наружные цепочки здания.
2. **Горизонтальные цепочки помещений** — ось X плана (`|Direction.X| ≥ |Direction.Y|`).
3. **Вертикальные цепочки помещений** — ось Y плана.

Внутри групп горизонтальных и вертикальных цепочек первыми идут линии с наибольшей плотностью уникальных привязанных элементов на единицу длины (`BoundElementIds.Count / Length`).

---

## Создание размера (`PlanLineDimensioner.TryCreate`)

Единый контракт создания размерной линии для периметра и помещений:

1. **Тип размера:** горизонтальный, если `|Direction.X| ≥ |Direction.Y|`, иначе вертикальный.
2. **Вынос концов (`DimensionLineOverhangMm` = 150 мм):** `DimensionPlacement` удлиняет и периметр, и комнаты при сборке запроса (`DimensionLine`). `TryCreate` отбирает грани по `Line` (исходная длина) и ставит размер по `DimensionLine`.
3. **Фильтрация элементов:** свидетели — только видимые стены (`OST_Walls`) уровня `view.GenLevel`. Несущие колонны в `NewDimension` не входят.
4. **Фильтрация граней по секущей плана:** берутся только грани, которые секущая Cut Plane пересекает по Z (`PlanDimensionSettings.CutZ`). Попадание на размерную линию считается по UV-коробке грани (четыре угла), не по геометрическому центру: длинная поперечная стена пересекает линию у края, а центр лежит далеко за порогом. Поперечное расстояние от коробки до линии не больше `FaceOffsetReachFactor` (1,5) × `PerimeterOffsetMm` (1000 мм) — и периметр, и комнаты. Продольный интервал коробки должен пересекаться с отрезком линии.
5. **Ориентация граней:** для стен отбираются только грани с нормалью вдоль размерной линии. Схлопывание параллельных граней с расстоянием вдоль оси ≤ `NearbyParallelFaceMm` (25 мм) оставляет одну грань (`DimensionFacePick`: более тонкую, при равенстве — более длинную).
6. **Создание:** если найдено менее 2 ссылок — цепочка пропускается. `NewDimension` пробуется до 3 раз на полном наборе; при отказе API или неположительном `Value` (в т.ч. −1 фут) размер удаляется и набор пробуется leave-one-out. Каждый отказ пишется в лог.

---

## Критичные требования Revit API

### Существующие размеры (`ExistingLinearDimensionPolicy.Apply`)
- До создания новых размеров существующие линейные размеры анализируются: заблокированные (`IsLocked`) или содержащие больше осей Grid, чем других ссылок, сохраняются, а их текст добавляется в карту препятствий раскладки. Остальные незаблокированные размеры удаляются.
- У многосегментных цепочек обращение к свойствам `Dimension.TextPosition` и `Dimension.IsLocked` вызывает `InvalidOperationException` — текст и признак блокировки читаются через `DimensionSegment`.

### Выноска текста

Поддерживаемый режим **«Long без видимой выноски»** на смешанной цепочке Long/Short:

- Параметр типа `DIM_LEADER` общий для всех размеров этого типа (новые и сохраняемые). Его включают один раз до snapshot на выбранных типах H/V (`TextShiftHelper.TryEnableTypeLeader`). Подготовка не пишет `TextPosition` и не вызывает `Regenerate`.
- Видимая выноска появляется, когда текст уведён с начала (`Show Leader When Text Moves` типа). Long оставляют в штатной позиции (`ResetTextPosition` / без смещения) — выноска не рисуется, даже если `DIM_LEADER = 1`.
- `HasLeader` (Revit 2020+) — экземпляр, не сегмент. У цепочки (`NumberOfSegments > 1`) setter бросает: свойство не вызываем. На одиночном размере (Revit 2020+) после `DIM_LEADER = 1` ставим `HasLeader = true`. В Revit 2019 свойства нет — только `DIM_LEADER`.
- Пока выноска на типе выключена, Revit возвращает off-line `TextPosition` на линию размера.
- Во время Apply прочие настройки типа (`DIM_LEADER_TYPE`, `DIM_LEADER_DISPLAY_CONDITION`, shoulder, стрелка) не меняются. Перед каждым off-line сегментом идемпотентно повторяется только `DIM_LEADER = 1` — ядро может сбросить флаг; кешировать по типу нельзя.
- Create и Apply — отдельные TX внутри `TransactionGroup`: поиск (`LabelBatchLayout`) идёт между ними, без открытой транзакции и без явного `Document.Regenerate`. Поиск не режется по времени: у каждой короткой подписи свой лимит слотов (`LabelSearchRange.All.CandidateCap`). Сбой записи откатывает группу (Create + Apply). Неразрешимые подписи остаются на штатной позиции после Create — `ResetTextPosition` не вызывается.
- Успех раскладки (`LabelViewApplyResult.Succeeded`) — только `AppliedValidated` всех целевых компонент. Прогноз полки (`LeaderPathVerified`) API цепочки не подтверждает и на итог вида не влияет. `DimensionResult.Partial` имеет `IsSuccess = true`, чтобы команда ленты не вернула `Result.Failed`.

Порядок off-line записи: `DIM_LEADER = 1` → `HasLeader = true` только если сегментов ≤ 1 и не Revit 2019 → `TextPosition`.

**Не поддерживается API (не заменять догадкой):** видимость выноски одного сегмента цепочки (в UI есть, в API нет); `HasLeader` / `LeaderEndPosition` / `Dimension.TextPosition` у многосегментной цепочки; отдельное включение выноски Long при общем `DIM_LEADER`; смена `DIM_LEADER_DISPLAY_CONDITION` и прочих параметров типа ради раскладки. Нативный путь полки на цепочке и сдвиг `TextPosition` сохраняемых размеров при `DIM_LEADER` 0→1 на хосте не подтверждены — если наблюдаются, остановить и описать факт, не обходить.

Раскладка текста — [`AutoDimension-TextLayout.md`](AutoDimension-TextLayout.md).

---

## Документы подсистем

| Документ | Содержание |
|---|---|
| [`AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md) | Алгоритм периметра: flood-fill поиск, фасадный пакет, наружная грань, отступ 1000 мм |
| [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md) | Алгоритм помещений: границы чистовой отделки IFC, веса, слияние, отступы, фильтрация |
| [`AutoDimension-TextLayout.md`](AutoDimension-TextLayout.md) | Раскладка текста: snapshot → greedy → Apply |

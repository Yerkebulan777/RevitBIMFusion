# Авторазмеры — алгоритм и оркестрация

Кнопка **AUTODIM** → `PlanDimensionCoordinator.Execute`. Конвейер только на активном Floor Plan (`Discipline` Architectural, Project North) с `GenLevel`. Диалог типов H/V открывается всегда.

Прогон создаёт недостающие подкатегории линий `01`…`14` и рисует снимок после каждой манипуляции `DimLine`, затем сразу скрывает слой. Контур эталона текста (`14 DIM Text`) рисуется в той же транзакции, что и размер, и тоже скрыт. Кнопка слоя тоже создаёт недостающие подкатегории. Кнопка слоя показывает его и следующим нажатием скрывает.

| Кнопка | Снимок после |
|---|---|
| **01 Contour** | `PerimeterContour` — наружная грань |
| **02 Perim** | `PerimeterContourOffset` — отступ 1000 мм |
| **03 Finish** | `RoomOffsetLineBuilder.Build` |
| **04 Gap** | `RoomFinishGapCloser.Close` |
| **05 Merge** | `MergeInsideRoom` |
| **06 Offset** | `ApplyOffset` |
| **07 Extend** | `RoomLineWallExtender.Extend` |
| **08 Cross** | `RoomLineMerger.Merge` |
| **09 Holes** | `RoomHolePairResolver.Apply` |
| **10 Shared** | фильтр 5.2 |
| **11 Nested** | фильтр 5.3 |
| **12 Extra** | фильтр 5.4 |
| **13 Cull** | фильтр 5.5 |
| **14 Text** | контур эталона размерного текста при создании размера |
| **15 Dims** | категория «Размеры» на виде (не подкатегория линий); AUTODIM перед созданием размеров её показывает |

`WallGapMm` и привязка Id линию не двигают — отдельного слоя нет. Предыдущие снимки `01`…`14` и старые `11 DIM *` снимаются. Существующие линейные размеры снимаются сразу после CutZ. Room Bounding не включается. Линии периметра и помещений — один record `DimLine`: комнаты держат ось и сегменты, периметр — `Geometry` после `CreateBound` / `CreateOffset`. В логе у каждой линии номер, создание или изменение и ElementId `DetailLine`.

Перед конвейером открывается WPF-диалог: линейные типы документа отдельно для горизонтальных и вертикальных цепочек. Имена пишутся в `Documents/RevitBIMFusion/AutoDimension.xml` при смене пункта и при Ок. При следующем открытии тип подставляется, если имя ещё есть в документе; иначе первый в списке. Ошибка XML диалог не блокирует. Отмена — `Result.Cancelled`, без изменений в модель. `PlanDimensionSettings` (`CutZ`, типы H/V) сбрасывается в `finally`.

Результат **AUTODIM**:
- Размеры выбранных типов по периметру и помещениям, сразу на виде.
- Контур эталона текста (`14 DIM Text`, зелёный, вес 5), скрыт до кнопки **14 Text**.
- Выделение элементов наружного периметра.

Снимки шагов фиксируются отдельной транзакцией до группы размеров: если группа размеров откатится, линии шагов на виде остаются (скрытые).

Итог раскладки (`LabelApply.Summarize` → `ToDimensionResult`) остаётся честным: вид — `Succeeded` / `Partial` / abort. `DimensionResult.Partial` при этом `IsSuccess = true`: TX размеров закоммичена, команда ленты возвращает `Result.Succeeded`, без error report. `Result.Failed` — только `Failure`. `Result.Cancelled` — отмена диалога.

---

## Фазы конвейера и транзакции

```
Диалог H/V. CutZ.

1. TX `ExistingLinearDimensionPolicy.Apply`
   └── locked / Grid>прочих — оставить + Outline; остальные линейные — Delete
   └── PlanHostSnapshot; collection видимых элементов

2. Периметр: Contour → Offset. Снимки 01 и 02.
3. Помещения целиком: Finish → Gap → RoomMerge → Offset → Extend → CrossMerge → Holes → Shared → Nested → Extra → Cull → Attach Id
4. TX линий: снятие прошлых снимков, рисунок 01…13, слои скрыты
5. `TransactionGroup` AUTODIM
   └── TX Create: снятие `11 DIM *` и прошлого `14 DIM Text` → показ категории «Размеры» → `DIM_LEADER = 1` → `CreateDimensionsInOrder` → контур `14 DIM Text`, слой скрыт
   └── Snapshot + `LabelBatchLayout` вне TX
   └── TX Apply: только `TextPosition`
   └── `Assimilate`; выделение элементов периметра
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
5. **Ориентация граней:** для стен отбираются только грани с нормалью вдоль размерной линии. Схлопывание параллельных граней с расстоянием вдоль оси ≤ `NearbyParallelFaceMm` (25 мм) оставляет одну грань (`DimensionFacePick`: более тонкую, при равенстве — более длинную). Грани **одной** стены с Δalong + 25 мм < max(Thickness) (выемка; глубже толщины — уже не выемка; 25 мм — запас к неточному `Width`) схлопываются тем же правилом. Два торца одной стены (длина в плане ≤ Thickness + 25 мм) выемки снимаются оба — иначе оставшийся торец всё ещё свидетель. Длина грани — XY, без высоты. Хост грани — `Reference.ElementId` (у stacked-слоя — owner), не стена из обхода Id.
6. **Создание:** если найдено менее 2 ссылок — цепочка пропускается. `NewDimension` пробуется до 3 раз на полном наборе; при отказе API или неположительном `Value` (в т.ч. −1 фут) размер удаляется и набор пробуется leave-one-out. Каждый отказ пишется в лог.

---

## Критично: Revit API раскладки текста

### Существующие размеры (`ExistingLinearDimensionPolicy.Apply`)
Policy — фаза 1 выше. У многосегментных цепочек `Dimension.TextPosition` / `IsLocked` бросают `InvalidOperationException` — читать через `DimensionSegment`. Outline сохраняемых размеров уходит в сессию раскладки; в TX Create Policy повторно не зовут.

### Выноска текста

Поддерживаемый режим **«Long без видимой выноски»** на смешанной цепочке Long/Short:

- Параметр типа `DIM_LEADER` общий для всех размеров этого типа (новые и сохраняемые). Его включают один раз до snapshot на выбранных типах H/V (`TextShiftHelper.TryEnableTypeLeader`). Подготовка не пишет `TextPosition` и не вызывает `Regenerate`.
- Видимая выноска появляется, когда текст уведён с начала (`Show Leader When Text Moves` типа). Long оставляют в штатной позиции (`ResetTextPosition` / без смещения) — выноска не рисуется, даже если `DIM_LEADER = 1`.
- `HasLeader` (Revit 2020+) — экземпляр, не сегмент. У цепочки (`NumberOfSegments > 1`) setter бросает: свойство не вызываем. На одиночном размере (Revit 2020+) после `DIM_LEADER = 1` ставим `HasLeader = true`. В Revit 2019 свойства нет — только `DIM_LEADER`.
- Пока выноска на типе выключена, Revit возвращает off-line `TextPosition` на линию размера.
- Во время Apply прочие настройки типа (`DIM_LEADER_TYPE`, `DIM_LEADER_DISPLAY_CONDITION`, shoulder, стрелка) не меняются. Перед каждым off-line сегментом идемпотентно повторяется только `DIM_LEADER = 1` — ядро может сбросить флаг; кешировать по типу нельзя.
- Create и Apply — отдельные TX внутри `TransactionGroup`: поиск (`LabelBatchLayout`) между ними, без открытой TX и без `Document.Regenerate`. Потолок слотов — `LabelSearchRange.All.CandidateCap`. Сбой записи откатывает группу. Неразрешимые остаются на штатной позиции Create (`ResetTextPosition` не вызывают). `Succeeded` — только `AppliedValidated` всех целей; нативный путь полки цепочки на итог не влияет.

Порядок off-line записи: `DIM_LEADER = 1` → `HasLeader = true` только если сегментов ≤ 1 и не Revit 2019 → `TextPosition`.

**Не поддерживается API (не заменять догадкой):** видимость выноски одного сегмента цепочки (в UI есть, в API нет); `HasLeader` / `LeaderEndPosition` / `Dimension.TextPosition` у многосегментной цепочки; отдельное включение выноски Long при общем `DIM_LEADER`; смена `DIM_LEADER_DISPLAY_CONDITION` и прочих параметров типа ради раскладки. Нативный путь полки на цепочке и сдвиг `TextPosition` сохраняемых размеров при `DIM_LEADER` 0→1 на хосте не подтверждены — если наблюдаются, остановить и описать факт, не обходить.

Раскладка текста — [`AutoDimension-TextLayout.md`](AutoDimension-TextLayout.md).

---

## Документы подсистем

| Документ | Содержание |
|---|---|
| [`AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md) | Алгоритм периметра: flood-fill поиск, фасадный пакет, наружная грань, отступ 1000 мм |
| [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md) | Алгоритм помещений и таблица манипуляций `DimLine` |
| [`AutoDimension-TextLayout.md`](AutoDimension-TextLayout.md) | Раскладка текста: snapshot → greedy → Apply |

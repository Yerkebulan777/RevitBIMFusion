# Авторазмеры — алгоритм и оркестрация

Лента **AutoDIM 1–6** → тот же `PlanDimensionCoordinator.Execute` (`AutoDimensionStop`). Конвейер только на активном Floor Plan (`Discipline` Architectural, Project North) с `GenLevel`.

| Кнопка | Стоп | На виде |
|---|---|---|
| **AutoDIM 1** | периметр до offset 1000 мм | синие `DetailLine` (`11 DIM Stage`) |
| **AutoDIM 2** | IFC и локальный merge | `DetailLine` по весу (Invisible красный) |
| **AutoDIM 3** | + inward-offset и дотяг | те же цвета по весу |
| **AutoDIM 4** | + общий merge | те же цвета по весу |
| **AutoDIM 5** | + hole-пары и фильтр 5.2–5.5 (отсев) | те же цвета по весу, без коротких и Invisible |
| **AutoDIM 6** | + Id и размеры | как раньше; диалог типов H/V |

1–5 диалог не открывают. Предыдущие `11 DIM *` снимаются. Существующие линейные размеры снимаются сразу после CutZ. На 2–5 периметр не рисуется, collection видимых элементов не выполняется. Room Bounding не включается: топология помещений берётся из проекта как есть. Линии периметра и помещений — один record `DimLine` (`DimensionModels`): комнаты держат ось и сегменты, периметр — `Geometry` после `CreateBound` / `CreateOffset`.

На **AutoDIM 6** перед конвейером открывается WPF-диалог: линейные типы документа отдельно для горизонтальных и вертикальных цепочек. Имена пишутся в `Documents/RevitBIMFusion/AutoDimension.xml` при смене пункта и при Ок. При следующем открытии тип подставляется, если имя ещё есть в документе; иначе первый в списке. Ошибка XML диалог не блокирует. Отмена — `Result.Cancelled`, без изменений в модель. `PlanDimensionSettings` (`CutZ`, типы H/V) сбрасывается в `finally`.

Результат **AutoDIM 6**:
- Размеры выбранных типов по периметру и помещениям.
- В Debug — AABB эталона текста (`11 DIM Proxy`, вес 5).
- Выделение элементов наружного периметра.

Результат **AutoDIM 1–5**: снятие существующих линейных размеров (как Policy: locked/Grid остаются) и линии этапа (`11 DIM Stage`). AutoDIM 1 — синие. AutoDIM 2–5 — цвет по `BoundaryWeight`: Insulation голубой, RoomHole оранжевый, Wall синий, Auxiliary фиолетовый, Invisible красный. На AutoDIM 5 короткие и Invisible уже сняты отсевом.

Итог раскладки (`LabelApply.Summarize` → `ToDimensionResult`) остаётся честным: вид — `Succeeded` / `Partial` / abort. `DimensionResult.Partial` при этом `IsSuccess = true`: TX размеров закоммичена, команда ленты возвращает `Result.Succeeded`, без error report. `Result.Failed` — только `Failure`. `Result.Cancelled` — отмена диалога.

---

## Фазы конвейера и транзакции

```
CutZ (все кнопки). Диалог H/V — только AutoDIM 6.

1. TX `ExistingLinearDimensionPolicy.Apply` (все кнопки)
   └── locked / Grid>прочих — оставить + Outline; остальные линейные — Delete
   └── PlanHostSnapshot; collection видимых элементов — AutoDIM 1 и 6

2. Контур периметра (временная TX с RollBack)
   └── Finder → OuterFace → Offset 1000 мм
   └── AutoDIM 1: TX синих линий, выход

3. Помещения до выбранного стопа (`RoomBoundaryPipeline.Build`)
   └── AutoDIM 2: IFC + локальный merge
   └── AutoDIM 3: + offset и дотяг
   └── AutoDIM 4: + общий merge
   └── AutoDIM 5: + hole-пары и фильтр 5.2–5.5 (отсев в том же порядке, что и полный прогон)
   └── 2–5: TX линий по весу, выход (без Id; 2–4 ещё и без hole-пар и фильтра)

4. AutoDIM 6 (`TransactionGroup` + два TX)
   └── hole-пары → фильтр → Attach Id
   └── TX Create: снятие `11 DIM *` → `DIM_LEADER = 1` → `CreateDimensionsInOrder`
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
Policy — фаза 1 выше. У многосегментных цепочек `Dimension.TextPosition` / `IsLocked` бросают `InvalidOperationException` — читать через `DimensionSegment`. На AutoDIM 6 Outline сохраняемых размеров уходит в сессию раскладки; в TX Create Policy повторно не зовут.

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
| [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md) | Алгоритм помещений: границы чистовой отделки IFC, веса, слияние, отступы, фильтрация |
| [`AutoDimension-TextLayout.md`](AutoDimension-TextLayout.md) | Раскладка текста: snapshot → greedy → Apply |

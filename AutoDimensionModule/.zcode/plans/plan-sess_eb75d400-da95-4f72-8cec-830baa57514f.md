## Суть изменений

Перенос отсевов с post-merge на pre-merge (на уровне отдельных сегментов, до merge коллинеарных) + увеличение per-room offset-merge gap до 1000 мм.

## Финальные правила

**Новый pre-merge отсев сегментов** (вместо 2b.7 и 2c.4'), применяется к каждому `RoomBoundarySegment` до 2b.6. Утеплитель (`WallModelGroupHelper.IsInsulationWall`) — глобальное исключение, всегда оставить. Иначе сегмент отбрасывается, если его `BoundaryElement`:
1. категория `OST_RoomSeparationLines` (все разделители, без проверки длины — замена старого «только длиннее 1000 мм»);
2. категория `OST_StructuralColumns` (перенесено из 2c.4');
3. `Wall` и `WallType.Kind == WallKind.Curtain` (витражи — явно по Revit-Kind, не по «Группа модели»);
4. `Wall` и `wall.IsHidden(view)` (все невидимые, без проверки ширины, без исключений);
5. `Wall` и `FootToWholeMm(wall.Width) < 50 мм` (тонкие, не утеплитель);
6. `Wall` и `WallModelGroupHelper.IsTemporaryStructureWall` (перенесено из 2c.4').

**Per-room offset merge**: gap вдоль оси = **1000 мм** (был 300), Δperp остаётся 300 мм.

## Файлы

### 1. `Services/RoomBoundaryPreFilter.cs` (НОВЫЙ)
Статический класс `RoomBoundaryPreFilter.Apply(IReadOnlyList<RoomBoundarySegment>, ViewPlan, Dictionary<ElementId,Element?>, ILogger?) → IReadOnlyList<RoomBoundarySegment>`. Те же приёмы, что в `RoomBoundaryPostFilter`: `RoomBoundaryCollector.GetCachedElement` для кэша, счётчики в лог (separation/column/curtain/hidden/thin/temporary), `FootToWholeMm` для ширины, `_structuralColumnCategoryId`/`_roomSeparationCategoryId` как статические `ElementId`. Порядок проверок важен только для счётчиков (first-match-wins); утеплитель проверяется первым как override.

### 2. `Services/RoomBoundaryCollector.cs`
- В `Collect`: создать `elementCache` раньше, вызвать `RoomBoundaryPreFilter.Apply(segments, view, elementCache, logger)` **до** merge, удалить вызов `FilterLongRoomSeparationLines`.
- Удалить: `FilterLongRoomSeparationLines`, `_roomSeparationMaxKeepLength`, `IsRoomSeparationElement`, поле `_roomSeparationCategoryId` (переезжает в pre-filter).
- Упростить: `MergeCollinearBoundariesPerRoom`/`ForRoom` возвращают просто `List<RoomBoundarySegment>` (tuple `AllPayloadsAreRoomSeparation` мёртв — все разделители уже отсеяны pre-merge).
- Обновить лог `Шаг 2b`: убрать «разделители>{SeparationMm}мм отфильтрованы», убрать `filtered.FilteredHiddenThin`, добавить счётчики pre-filter.

### 3. `Services/RoomOffsetLineBuilder.cs`
- Удалить `IsNonDimensionableLine`, поле `_structuralColumnCategoryId`, строку `perRoom = [.. perRoom.Where(line => !IsNonDimensionableLine(...))]` (переехало в pre-filter на уровень сегментов).
- В `Build`: per-room `MergeLines(built, RoomOffsetMergeMm, RoomOffsetMergeGapMm, sameRoom)` — gap меняется с `RoomOffsetMergeMm` (300) на `RoomOffsetMergeGapMm` (1000). Δperp остаётся `RoomOffsetMergeMm`. Cross-room `MergeLines` не трогать.

### 4. `Services/RoomBoundaryPostFilter.cs`
- Удалить правило `hiddenThin` (строки 69–80) — стены уже отфильтрованы pre-merge.
- Удалить `FilteredHiddenThin` из `Result` и обновить XML-комментарий класса.

### 5. `Core/DimensionThresholds.cs`
- Удалить `RoomSeparationMaxKeepMm` (больше не используется).
- Добавить `RoomOffsetMergeGapMm = 1000.0` с комментарием «max gap вдоль оси при per-room merge offset-линий (2c.4)».
- Обновить комментарий `RoomOffsetMergeMm`: «max Δperp offset per-room (2c.4) и cross-room (2c')» (убрать «max gap — только per-room»).
- `RoomBoundingWallMinWidthMm` (50мм) — оставляем, используется в новом pre-filter для thin-wall.

### 6. `Docs/AutoDimension.md`
- Карта шагов: 2b → «pre-filter сегментов + merge коллинеарных внутри комнаты»; 2b' → убрать hiddenThin; 2c → убрать «2c.4'» из подшагов.
- Диаграмма mermaid: переименовать `2b.7` → `2b.6' pre-filter`, убрать `hiddenThin` из 2b'.
- Переписать §2b.7 → «pre-filter сегментов до merge»: 6 правил + утеплитель-исключение.
- §2b' (пост-фильтры): убрать hiddenThin из цепочки правил и таблицы.
- §2c.4: gap 300 → 1000 мм.
- §2c.4' удалить (раздел целиком).
- Таблица констант: убрать `RoomSeparationMaxKeepMm`, добавить `RoomOffsetMergeGapMm` = 1000 мм, обновить строку `RoomOffsetMergeMm`.

### 7. `AutoDimensionModule/AGENTS.md`
- `RoomBoundaryCollector.cs` роль — убрать «отсев длинных разделителей».
- Добавить строку `Services/RoomBoundaryPreFilter.cs` (pre-merge отсев: room separation / curtain / hidden / thin / temp / column; утеплитель — исключение).
- `RoomOffsetLineBuilder.cs` роль — убрать «отсев колонн и временных конструкций (2c.4')», обновить «merge `RoomOffsetMergeMm` (Δperp 300) + `RoomOffsetMergeGapMm` (gap 1000)».
- `RoomBoundaryPostFilter.cs` роль — убрать hiddenThin.
- `WallModelGroupHelper.cs` роль — убрать «2c.4'».

## Примечания
- Curtain-проверка явно по `WallType.Kind == WallKind.Curtain` (как в `RoomLineWallExtender` 2c.6), НЕ через `WallModelGroupHelper.IsCurtainWall` — пользователь указал именно `WallType.Kind`.
- Поведение «смешанной merge-линии» (стеновая часть + разделитель) меняется: разделитель отсекается pre-merge, стеновая часть остаётся как самостоятельный сегмент и мерджится только с другими стеновыми. Это намеренно (см. запрос).
- Тестов нет: модуль Revit-coupled, существующих тестов для `AutoDimensionModule` нет (только `GeometryUtils.Tests`); новый pre-filter тоже Revit-coupled, без mocked `Document` не тестируется.
- `elementCache` теперь создаётся до pre-filter и пробрасывается сквозь pre-filter → merge → post-filter (один кэш на весь `Collect`).
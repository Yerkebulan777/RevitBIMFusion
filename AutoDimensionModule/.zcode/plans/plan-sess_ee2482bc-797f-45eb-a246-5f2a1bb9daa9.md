Упрощение room-merge алгоритма (шаг 9) + мелочи по room-пайплайну. Все правки БЕЗ изменения поведения; инварианты жадности (A: группа обязана продолжать merge до фикс-пойнта; B: пересчёт offset между проходами) сохраняются.

## Этап 1 — безопасные правки (нулевой риск)

### 1.1. Убрать мёртвый параметр `canMergeExtra` из `ParallelLineMerger`
Единственный вызывающий `Merge` (`RoomLineMerger.MergePass`) никогда не передаёт предикат — `grep canMergeExtra` по репо находит только декларации.
- `RevitUtils/Helpers/ParallelLineMerger.cs:65-69` — убрать параметр из сигнатуры `Merge<T>`
- `:131`, `:204` — убрать проброс в `CanMerge`
- `:176` — убрать из сигнатуры `CanMerge<T>`, тело заканчивать на `AlongConnected(...)`
Экономия: ~6 строк.

### 1.2. Убрать мёртвый guard в `BuildRoomOrder`
`RoomDimensionService.cs:53-56` — `if (chain.Rooms.Count == 0) continue;` никогда не срабатывает: `RoomLine.Rooms` конструируется в `RoomOffsetLineBuilder.cs:71` (`[boundary.Room]`, 1 элемент) и `RoomLineMerger.cs:128-135` (`SelectMany` по непустым членам). Удалить ветку. Экономия: ~4 строки.

### 1.3. `TryBuildDimensionLine` → `private`
`RoomDimensionService.cs:69` — единственный вызов внутренний (`:21`). Понизить видимость. 0 строк, +инкапсуляция.

### 1.4. Инлайн однострочников в `RoomLineMerger`
- `MergePass` (`:55-56`) — заменить оба вызова (`:24`, `:34`) на прямой `ParallelLineMerger.Merge(mergeable, DimensionThresholds.FinishBoundaryMergeMm, DimensionThresholds.FinishBoundaryMergeGapMm)`.
- `BuildInitialLine` (`:58-59`) — заменить `rawLines.Select(BuildInitialLine)` (`:22`) на лямбду.
Экономия: ~4 строки.

### 1.5. Кэшировать `Dominant(members)` в `BuildRoomLine`
Сейчас `Dominant` считается дважды для финальной группы: на `:119` и внутри `ResolveGroupPerpOffset` (`:107`). Поменять сигнатуру `ResolveGroupPerpOffset(group, members)` → `ResolveGroupPerpOffset(group, members, dominant)`, передавать уже вычисленный `dominant` из обоих вызывающих мест (`CollapseGroup:67`, `BuildRoomLine:119`). Fast-path `members.Count == 1` (`:102-105`) использует `dominant.OffsetMm` (== `members[0].OffsetMm`). Экономия: ~4 строки + один линейный обход.

### 1.6. Rename `chain(s)` → `line(s)`
`RoomDimensionService.cs` (~7 вхождений) и `RoomLineWallExtender.cs` (~8 вхождений) — «цепочка» пережиток старого cross-room шага, теперь это просто `RoomLine`. Механический rename параметров/локальных.

## Этап 2 — убрать двойную вложенность payload (средний риск, инвариант A)

### 2.1. `MergedLine<List<RoomLine>>` → `MergedLine<RoomLine>`
Сейчас payload = `IReadOnlyList<List<RoomLine>>` (список списков), а метод `Members` существует только чтобы разворачивать эту искусственную вложенность. После смены типа payload всегда плоский.

- `RoomLineMerger.cs` — везде `MergedLine<List<RoomLine>>` → `MergedLine<RoomLine>`
- `BuildInitialLine` (после инлайна — в лямбде `:22`): `[line]` вместо `[[line]]`
- `CollapseGroup:75`: `[.. members]` вместо `[members]`
- **Удалить метод `Members`** (`:78-79`), оба вызова (`:67`, `:118`) заменить на `group.Payloads`
- `ParallelLineMerger.BuildMergedLine:267` — `SelectMany(item => item.Payloads)` при `T = RoomLine` даёт `List<RoomLine>` (было `List<List<RoomLine>>`); поведение тождественно, т.к. `[[a],[b,c]] → [a,b,c]` в обоих слоях.

Экономия: ~6 строк + главный выигрыш по читаемости (исчезает «payload = список RoomLine, а каждый RoomLine уже может быть группой»).

## Проверка

- `dotnet build RevitBIMFusion.sln -c Debug.R25` — должна собраться чисто (0 ошибок). Это подтвердит корректность смены типа `MergedLine<RoomLine>` (типы должны сойтись).
- Существующие предупреждения (`CommonUtils`, `RevitUtils/LinkHelper`, `ExportModule/PdfFilesMerger`) — не мои, не трогаю.
- Тест-прогон на Revit-модели с длинным рядом граней (где offset перескакивает порог 1000/3000 мм между проходами — это §9.2) — рекомендован после Этапа 2 для подтверждения инварианта A, но требует Revit; если нет возможности, остановиться на успешной компиляции + ручной сверке лога `merge (после offset): {Raw} → {Groups} за {Passes} проход(ов)`.

## Что НЕ трогаю (средний/высокий риск, вне выбранного уровня)
- Слияние циклов `AddSegments` + `AppendPolygonPoints` в `RoomBoundaryCollector` (~18 строк, средний риск)
- Кортеж `(PerpOffset, OffsetMm)` в `ResolveGroupPerpOffset` (касается инварианта B напрямую)
- `ParallelLineMerger.CanMerge` — геометрическое ядро инварианта A
- Комментарии-«WHY» в `CollapseGroup`/`BuildRoomLine` — объясняют инварианты

## Ожидаемый итог
~24 строки чистого удаления + главный качественный выигрыш: исчезает двойная вложенность payload и метод-компенсатор `Members`. Сборка должна остаться чистой.
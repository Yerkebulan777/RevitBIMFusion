## Цель
При обрыве построения контура (`невозможно замкнуть все стеновые участки без самопересечения`) писать в DIM-лог компактную диагностику причины обрыва каждой из 142 попыток в мм.

## Изменения

### 1. `GeometryUtils/WallContourModels.cs`
Добавить две immutable записи в конец файла:

- `WallContourBreakInfo` — одна попытка:
  - `int StartIndex` (индекс стартового сегмента 0..N-1)
  - `bool Reverse` (направление обхода)
  - `int Connected` (сколько сегментов успело соединиться до обрыва)
  - `TopologyPoint CurrentPoint` (точка, из которой не нашлось кандидата)
  - `double MinGap` (минимальный gap до ближайшего неиспользованного сегмента в футах)
  - `int NearestIndex` (индекс этого ближайшего сегмента, -1 если неиспользованных нет)
  - `WallContourBreakReason Reason` (перечисление: `NoCandidates` / `AllIntersect` / `AllCollinear`)

- `enum WallContourBreakReason { NoCandidates, AllIntersect, AllCollinear }`

### 2. `GeometryUtils/WallContourBuilder.cs`
- В `TryBuild`, при возврате `null` (строка 84: `selected is null`), собрать `WallContourBreakInfo`:
  - `MinGap`/`NearestIndex` — посчитать по `CreateCandidates` (минимум `candidate.Gap`, индекс `candidate.Index`).
  - `Reason` определяется по содержимому кандидатов:
    - нет неиспользованных → `NoCandidates`;
    - есть, но все отклонены `TryAppendCandidate` по пересечению → `AllIntersect`;
    - иначе → `AllCollinear` (отклонены проверкой коллинеарности в `TryAppend`).
  - Чтобы отличить `AllIntersect` от `AllCollinear`, добавить внутренний private helper `ClassifyBreak(candidates, edges, tolerance)`, который перебирает кандидатов и повторяет логику `TryAppendCandidate` в «dry-run» — но проще: модифицировать `TryAppendCandidate`, чтобы он возвращал enum причины отказа вместо `bool`, а конвертация `false → null` делается в `TryBuild`.
- `TryBuild` возвращает не `WallContourBuildResult?`, а кортеж/новый приватный record `TryBuildOutcome(WallContourBuildResult? Result, WallContourBreakInfo? Break)` — либо просто передаёт break через out-параметр.
- `Build` собирает все `WallContourBreakInfo` из 142 попыток в `List<WallContourBreakInfo>` и кладёт в результат `Failure(...)` через новую перегрузку, добавляющую поле `Breaks` в `WallContourBuildResult`.

### 3. `GeometryUtils/WallContourModels.cs`
Расширить `WallContourBuildResult`:
- добавить `IReadOnlyList<WallContourBreakInfo> Breaks` (по умолчанию пустой, чтобы не ломать существующий конструктор `Failure`).
- обновить конструктор `record` (record автоматически генерирует `with`-копию; добавляем поле в декларацию, даём значение по умолчанию `[]` через свойство init или дополнительный конструктор).

### 4. `AutoDimensionModule/Services/PerimeterContourBuilder.cs`
- В `Build`, при `contour.FailureReason is not null` (строка 23), перед возвратом `EmptyResult` — залогировать `contour.Breaks` через `logger?.LogWarning`. Формат одной строки (мм, фут→мм без сдвига через `UnitManager.FootToMm`):
  ```
  Контур периметра: обрыв попытки start={StartIdx} rev={Reverse} соединено={Connected}/{Total} current=({Cx},{Cy}) мм ближайший@{NearestIdx} gap={GapMm} мм причина={Reason}
  ```
- Логировать все 142 строки уровня WRN компактно (по одной). Для единственного обрыва причины (все попытки дошли до 0 соединённых) это выльется в 142 строки — допустимо для диагностического поиска, после устранения причины лог вернётся к 1 строке.

## Файлы для правки
1. `GeometryUtils/WallContourModels.cs` — 2 record + 1 enum + поле в result.
2. `GeometryUtils/WallContourBuilder.cs` — сбор `WallContourBreakInfo` в `TryBuild`, классификация причины, сбор в `Build`.
3. `AutoDimensionModule/Services/PerimeterContourBuilder.cs` — вывод `Breaks` в лог в мм.

## Что НЕ трогается
- `WallContourSourceSegment`, логику выбора кандидатов, пороги, поиск периметра — только диагностический вывод.
- API `PerimeterContourBuilder.Build` / `PerimeterDimensionService.DrawDebugLines` — без изменений сигнатур.
- Существующий лог `Шаг 1c debug` остаётся как есть.

## Проверка после изменений
- `dotnet build GeometryUtils/GeometryUtils.csproj` и `dotnet build AutoDimensionModule/*.csproj`.
- Перезапуск Auto Dimension в Revit → в `Logs/DIM/*.log` вместо одной строки `невозможно замкнуть...` увидим 142 строки с причинами; по `gap` и `current` координатам найдём проблемный узел (внутренняя стена, щель > 1500 мм, и т.п.).
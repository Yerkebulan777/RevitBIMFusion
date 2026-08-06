## Корень проблемы

`PerimeterContourOffset.SignedDistanceByCentroid` (`PerimeterContourOffset.cs:79-98`) выбирает сторону offset по правилу **«midpoint смещённой стороны дальше от центроида всех линий контура»**. Это верно только для выпуклых планов.

Для U/L/H-образных планов и планов с нишами/крыльями центроид масс лежит **снаружи тела здания** (в «кармане» формы). На вогнутом фасаде «дальше от центра» указывает **внутрь** → линия уходит внутрь. Это и есть симптом.

Ground-truth «снаружи» уже есть в коде: **flood-grid** `GridFloodFill.IsOutside(x, y)` (`GridFloodFill.cs:483`) — нечувствителен к форме плана. Сетка уже строится в `PerimeterElementFinder.FindPerimeterElements` (`:53`) и сегодня **выбрасывается**. По правилу reuse > new-build — пробросить её до offset.

## План (минимальный дифф, без новых абстракций)

**1. `PerimeterFindResult.cs`** — добавить поле `GridFloodFill? FloodGrid`. Оба существующих `new PerimeterFindResult(...)` (`PerimeterElementFinder.cs:48,71`) обновить: пустой кейс → `null`, основной → `grid`. Сетка уже построена локально в `FindPerimeterElements` (`:53`); просто передать её в результат вместо discard.

**2. `PerimeterContourOffset.cs`** — заменить centroid-эвристику на grid-запрос:
- `Apply(IReadOnlyList<Line>, ILogger)` → `Apply(IReadOnlyList<Line>, GridFloodFill?, ILogger)`.
- Новое `ResolveOutwardSign(Line, GridFloodFill?)`: сместить пробы midpoint на ±distance по перпендикуляру, проверить `grid.IsOutside(x,y)` для обеих; выбрать sign, дающий Outside. Это ровно та же логика, что в `GridFloodFill.VoteOutsideSide`/`MeasureOutsideLength` — один и тот же API, тот же сигнал, что уже фильтровал периметр.
- **Fallback** (ваш «не знаю» → решаю минимально-безопасно): если `FloodGrid == null` (ранний return без geometry) **или** обе пробы Outside/обе не-Outside (крайний случай у края сетки/тонкой стены) — сохранить сегодняшнюю centroid-эвристику как tiebreak. Дёшево, не ломает то, что работает на простых планах, страхует редкую grid-неоднозначность. Метод `SignedDistanceByCentroid` остаётся как приватный fallback.

**3. `PerimeterDimensionService.cs:23`** — единственный вызов `Apply`; пробросить `perimeter.FloodGrid` (уже доступен в `DrawDebugLines(view, PerimeterFindResult perimeter, ...)`).

## Что НЕ меняется
- `PerimeterContour`, merge, угол-сопряжение — нетронуто (там не баг).
- Формат `BuildResult`, `WallContourEdge`, формулы offset/extension — те же.
- Thresholds в `DimensionThresholds.cs` — те же.

## Тест
Баг геометрический, pipeline зависит от Revit (ViewPlan, Transaction) — unit-test без Revit невозможен (как и для остального модуля; тестов этого слоя в репо нет, ponytail: ceiling отмечен). Проверка: `dotnet build` всего решения + ручной запуск команды на U/L-плане с подтверждением, что линии уходят наружу. Лог шага 1c offset уже печатает `офсетнуто/fallback/dist` — по числу fallback-ов видно, как часто срабатывает grid vs centroid.

## Зоны риска
- Поле в `record` → конструктор меняется, но `PerimeterFindResult` конструируется ровно в 2 местах (проверено grep) — линейное изменение.
- `GridFloodFill` — sealed class из RevitUtils, уже `public`, поле `null`-safe.
- Поведение на простых (выпуклых) планах не меняется: grid однозначно Outside снаружи, centroid-fallback не срабатывает.

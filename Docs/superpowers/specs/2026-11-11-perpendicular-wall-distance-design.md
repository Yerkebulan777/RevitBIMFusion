# Design: Учёт расстояния до перпендикулярных стен в OwnWallMaxMm

## 1. Контекст и проблема

При склейке и размещении цепочек размеров (этапы 08, 09, 12) действует порог `DimensionThresholds.OwnWallMaxMm = 1500 мм`.
В методе `PlanWallAxes.FindOwnWallBeyondLimit` проверялись только параллельные стены линии (`SegmentMergePredicate.ArePerpendicular(shiftNormal, wall.Direction)`).
Если стена помещения перпендикулярна размеру (например, вертикальная стена при горизонтальном размере), проверка пропускалась (`continue`), и размер мог уйти от торца стены дальше 1500 мм (как в случае со стеной 5196831 и размером 7027632).

## 2. Цели и требования

1. **Учёт перпендикулярных стен:** В `PlanWallAxes.FindOwnWallBeyondLimit` рассчитывать расстояние до перпендикулярных стен из набора `ownWalls`.
2. **Пересечение:** Если ось размера пересекает перпендикулярную стену (попадает в диапазон проекции её оси на `shiftNormal`), расстояние считается равным **0** (лимит не нарушен).
3. **Выход за торец:** Если ось размера находится за пределами стены, расстояние вычисляется от ближайшего торца (крайней точки оси стены вдоль `shiftNormal`) до размерной линии.
4. **Контроль порога:** Если расстояние превышает `limitMm` (1500 мм при сонаправленных нормалях, 750 мм при встречных) — фиксировать превышение (`wall-axis HostId gap>limit`), блокируя выбор недопустимой оси.
5. **Тесты:** Добавить unit-тесты в `AutoDimensionModule.Tests/PlanWallAxesTests.cs`, подтверждающие корректность для параллельных, пересекающих и отстоящих перпендикулярных стен.

## 3. Не-цели (Non-goals)

- Не менять логику для параллельных стен.
- Не менять числовые значения порогов (`OwnWallMaxMm` остаётся 1500 мм).
- Не затрагивать расчёт бонуса `FindFarthestOwnWallGap`.

## 4. Архитектурное решение

В `PlanWallAxes.FindOwnWallBeyondLimit`:

- Для каждой стены `wall` из `ownWalls`:
  - Если стена параллельна цепочке (`SegmentMergePredicate.ArePerpendicular(shiftNormal, wall.Direction)`):
    `gap = Math.Abs(newPerp - wall.Start.DotProduct(shiftNormal))`
  - Иначе если стена перпендикулярна цепочке (`SegmentMergePredicate.AreParallel(shiftNormal, wall.Direction)`):
    Проекции концов оси стены на `shiftNormal`:
    `p1 = wall.Start.DotProduct(shiftNormal)`
    `p2 = wall.End.DotProduct(shiftNormal)`
    `min = Math.Min(p1, p2)`, `max = Math.Max(p1, p2)`
    Если `newPerp < min`: `gap = min - newPerp`
    Иначе если `newPerp > max`: `gap = newPerp - max`
    Иначе (`min <= newPerp <= max`, размер пересекает диапазон стены): `gap = 0`
  - Иначе (наклонная/диагональная стена):
    `continue;` (пропускается, так как не имеет выделенного ортогонального выноса).
  - Если `gap > 0` и `!IsWithinWallAxisLimit(gap, limitMm)`: возвращаем `(wall, gap)`.

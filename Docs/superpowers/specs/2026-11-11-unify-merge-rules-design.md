# Дизайн: Упрощение правил склейки и унификация расстояния до своих стен

## Назначение и контекст

В алгоритме расстановки размеров действуют проверки расстояния размерной линии до своих стен на этапах 10 (отбор дубликатов) и 12 (склейка линий по всему плану):

1. **Склейка пар (этап 12, `RoomLineMerger`):** В текущей реализации поперечный допуск зависит от весов объединяемых линий (`BoundaryWeight`: утеплитель 1500 мм, проём 2000 мм, кладка 2500 мм, вспомогательная 3000 мм), вычисляется как среднее двух весов, увеличивается на 500 мм при общей комнате и делится на 2 при встречных нормалях. Требуется упростить это до единого геометрического правила: $\le 3000$ мм для сонаправленных нормалей и $\le 1500$ мм для встречных нормалей.
2. **Проверка расстояния до своих стен (`wall-axis`, этапы 10 и 12):**
   - На этапе 12 порог `OwnWallMaxMm` (1500 мм) сейчас необоснованно делится пополам до 750 мм при встречных нормалях.
   - На этапе 10 (`DuplicateLineFilter.CanAdoptTransferredFaces`) расстояние до передаваемых граней вычислялось через локальный метод по 3D-центрам граней (`FaceCenters`), тогда как на этапе 12 в `PlanWallAxes.FindOwnWallBeyondLimit` используется геометрически более точный расчёт по осям стен.
   - Требуется унифицировать расчёт расстояния до параллельных и перпендикулярных стен в **единый метод без дублирования кода**, применив его одинаково на этапах 10 и 12 с единым фиксированным порогом `OwnWallMaxMm = 1500 мм` (без деления на 2).

---

## Цели и не-цели

- **Цель:** Упростить проверку поперечного расстояния между линиями кандидатной пары на этапе 12 до единого правила: $\le 3000$ мм для попутных нормалей, $\le 1500$ мм для встречных нормалей (через `pair.GetGapLimitForShift(MergeMaxPerpMm)`).
- **Цель:** Исключить зависимость допуска склейки от весов линий (`InsulationMergePerpMm`, `RoomHoleMergePerpMm`, `BrickworkMergePerpMm`, `AuxiliaryMergePerpMm`) и надбавки за общую комнату (`SameRoomMergePerpExtraMm`).
- **Цель:** Выделить **единый метод расчёта зазора до стены** `PlanWallAxes.CalculateWallGap(Axis wall, XYZ shiftNormal, double perpOffset)`:
  - Для параллельных стен: расстояние между осью стены и размерной линией по нормали сдвига.
  - Для перпендикулярных стен: **0**, если стена пересекает размерную линию; если не пересекает — расстояние до ближайшей точки оси стены (торца).
- **Цель:** Использовать этот единый метод для проверки расстояния до стен как на этапе 12 (`RoomMergePair.GetOwnWallRejectionReason`), так и на этапе 10 (`DuplicateLineFilter.CanAdoptTransferredFaces`), устранив дублирование и расхождения.
- **Цель:** Убрать деление `OwnWallMaxMm` (1500 мм) на 2 при встречных нормалях на этапе 12 (всегда действует единый предел 1500 мм).
- **Цель:** Сохранить пороги `MergeMaxPerpMm` (3000 мм) и `OwnWallMaxMm` (1500 мм) настраиваемыми в каталоге и XML, поддержав плавную миграцию старых файлов конфигурации.
- **Не-цель:** Не менять продольный зазор вдоль линий `CollinearGapMm = 1000 мм`.
- **Не-цель:** Не менять порог `OwnWallMaxMm = 1500 мм` численно.
- **Анти-цель:** Не допускать дублирования логики вычисления расстояния до стен между модулями и классами.

---

## Единая геометрическая модель расстояния до стен

Метод `PlanWallAxes.CalculateWallGap(Axis wall, XYZ shiftNormal, double perpOffset)`:

```
                  Параллельная стена:
                  ═════════════════════════════  Ось стены
                           ▲
                           │  gap = |perpOffset - wallPerp|
                           ▼
                  ─────────────────────────────  Размерная линия (perpOffset)

                  Перпендикулярная стена (пересечение):
                           ║
                  ─────────╫───────────────────  Размерная линия (gap = 0)
                           ║
                           ║

                  Перпендикулярная стена (за торцом):
                           ║
                           ║ Торец стены (min/max)
                           ▲
                           │  gap = расстояние до ближайшего торца
                           ▼
                  ─────────────────────────────  Размерная линия (perpOffset)
```

1. **Параллельная стена** (`SegmentMergePredicate.ArePerpendicular(shiftNormal, wall.Direction)`):
   $$\text{gap} = |\text{perpOffset} - \text{wall.Start} \cdot \vec{n}|$$
2. **Перпендикулярная стена** (`SegmentMergePredicate.AreParallel(shiftNormal, wall.Direction)`):
   Проекция концов стены на нормаль сдвига: $p_1 = \text{wall.Start} \cdot \vec{n}$, $p_2 = p_1 + (\text{wall.Direction} \cdot \vec{n}) \times \text{Length}$.
   Диапазон: $min = \min(p_1, p_2)$, $max = \max(p_1, p_2)$.
   - Если $min \le \text{perpOffset} \le max$ (пересекает стену): $\text{gap} = 0$.
   - Если $\text{perpOffset} < min$: $\text{gap} = min - \text{perpOffset}$.
   - Если $\text{perpOffset} > max$: $\text{gap} = \text{perpOffset} - max$.
3. **Наклонная стена:** $\text{gap} = 0$ (не ограничивает ортогональный сдвиг).

Превышение фиксируется, когда $\text{gap} > \text{OwnWallMaxMm}$ (1500 мм).

---

## Детали реализации по компонентам

### 1. Единый метод в `PlanWallAxes.cs`

- Выделить чистую функцию:
  ```csharp
  internal static double CalculateWallGap(Axis wall, XYZ shiftNormal, double perpOffset)
  ```
- В `PlanWallAxes.FindOwnWallBeyondLimit`:
  Использовать `CalculateWallGap` для каждой стены из `ownWalls`. Возвращать первую стену, у которой $\text{gap} > \text{limitMm}$.

### 2. Применение на этапе 10 (`DuplicateLineFilter.cs` & `DuplicateLineSelection.cs`)

- В `DuplicateLineFilter.CanAdoptTransferredFaces`:
  - Вместо замера до `FaceCenters` проверять расстояние до стены передаваемой грани через единый метод `PlanWallAxes.CalculateWallGap`.
  - При наличии оси стены для передаваемой грани (по `HostId`) вызывается единый метод `CalculateWallGap`.
  - Для совместимости с синтетическими тестами, где нет стен Revit, сохраняется fallback на проекцию центра грани/линии.
  - Порог единый: `DimensionThresholds.OwnWallMaxMm` (1500 мм).

### 3. Применение на этапе 12 (`RoomLineMerger.cs` & `RoomMergePair.cs`)

- В `RoomMergePair.GetPairWallDistanceRejection`:
  - Убрать деление порога на 2 при встречных нормалях:
    `double limitMm = DimensionThresholds.OwnWallMaxMm;`
  - Проверка выполняется через `PlanWallAxes.FindOwnWallBeyondLimit` (тот же единый метод).
- В `RoomLineMerger.MergePerpLimit`:
  - Упростить расчёт до `pair.GetGapLimitForShift(DimensionThresholds.MergeMaxPerpMm)`.
  - В `DimensionThresholds.cs` добавить `MergeMaxPerpMm = 3000.0`.
  - Удалить или перенаправить старые весовые свойства (`InsulationMergePerpMm`, `BrickworkMergePerpMm` и т.д.).
- В `BoundaryWeight.cs`:
  - Удалить неиспользуемые методы `GetMergeGapMm` и `GetMergeToleranceMm`.

### 4. Каталог настроек и миграция XML (`DimensionSettingsCatalog.cs`, `DimensionAlgorithmSettings.cs`)

- В каталоге настроек:
  - Добавить `MergeMaxPerpMm` («Δperp: склейка пар», 3000 мм, этап `CrossMerge`).
  - Удалить 5 старых весовых элементов каталога.
  - Обновить описание `OwnWallMaxMm`: единый порог 1500 мм без деления пополам для параллельных и перпендикулярных стен.
- В `DimensionAlgorithmSettings.cs`:
  - Чтение/запись `MergeMaxPerpMm`.
  - Миграция при чтении старых XML (если есть старые весовые теги, переносить в `MergeMaxPerpMm`).

### 5. Документация и тесты

- Обновить `Docs/AutoDimension-Rooms.md`, `Docs/AutoDimension-Merging.md`, `Docs/AutoDimension.md`.
- Обновить тесты `WeightedCollinearMergeTests.cs`, `PlanWallAxesTests.cs`, `DuplicateLineFilterTests.cs`, `DimensionAlgorithmSettingsTests.cs`.

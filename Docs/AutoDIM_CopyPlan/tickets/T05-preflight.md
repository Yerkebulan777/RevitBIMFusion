# T05 — Preflight и сопоставление сегментов без записи

**Тип:** [Required fix] · **Статус:** см. отчёт ниже · **Зависимость:** T04.

## Зачем

Нельзя сначала создать «похожий» размер, а потом объявить перенос успешным. До транзакции требуется доказать геометрическое соответствие всех witness/segments.

## Инструкция агенту

1. Построить целевую XY линию **с теми же начальной/конечной XY**, что у source. Для целевой геометрии использовать Z вычисленного target CutZ; проверить минимальную длину через `ShortCurveTolerance`.
2. Спроецировать `sourceWitness` и `targetWitness` на единичный XY axis исходной линии. Сверить **количество**, **порядок**, знаковые координаты, строго положительные интервалы и длины каждого сегмента.
3. Принять цепочку только если все witness попадают в независимые согласованные допуски `ε_pos`, `ε_segment`, `ε_angle` из T00 (стартовые: 0.5 мм, 0.5 мм, 0.1°); исходный `ValueOverride`/`ValueString` не использовать как измеренное расстояние. Отдельно проверить толщину стен в пределах `ε_width`.
4. Проверить source `DimensionType` в том же документе и соответствие `DimensionStyleType.Linear`; в T05 ввести **чистую геометрическую сигнатуру** существующей цепочки, без удаления/перезаписи. Поиск provenance-метки подключается в T07. До T07 `already-present` допустим только при доказанном геометрическом совпадении всех witness; иначе `ready`/`skip`.
5. В отчёте preflight для каждого исходного dimension ID дать либо `ready` с последовательностью целевых host/face и ожидаемыми сегментами, либо **один первичный код причины** (`host-not-found`, `ambiguous-host`, `face-not-found`, `ambiguous-face`, `segment-mismatch`, `out-of-view`, `unsupported`). Писать дополнительную детализацию в лог. Никакого `NewDimension` на этом этапе.
6. Для всего выбранного набора построить `CopyPreview`: количество `ready`, `already-present`, `unsupported`, `unmatched`, `ambiguous`; до записи показать понятное подтверждение по целевым видам, с отменой без изменений.

## Затрагиваемые файлы

**Зависимости:** `AutoDimensionModule/Models/PlanViewRun.cs`, `AutoDimensionModule/Services/DimensionPlacement.cs` (структура `DimensionPlacementRequest`), `AutoDimensionModule/Services/DimensionFaceClip.cs`, `AutoDimensionModule/Services/DimensionTextPositions.cs`.

**Новые (предложение):** `AutoDimensionModule/Services/DimensionCopyPreflight.cs`, простые `DimensionCopyPreview`/`DimensionCopyStatus` DTO.

## Риски и побочные эффекты

Несогласованный порядок witness или unit-conversion превращает 100 мм в другое значение; игнорирование Z при получении target faces приводит к пустой привязке. **Эффект:** preflight не пишет в модель; больше безопасных пропусков на нетиповых этажах.

## Приёмка

- [ ] Пропуск при потере даже одной ссылки или segment mismatch.
- [ ] Инверсия направления линии/порядка source не ломает честную сверку.
- [ ] Диалог `Cancel` после preview ничего не меняет.

**Проверка в Revit:** R01/R03/R05/R15; до нажатия «Применить» число размеров во всех видах неизменно.

## Отчёт

```text
Ticket: T05
Status: DONE (код) / Revit NOT RUN
Code impact: Новые вызовы `LevelHelper.GetCutPlaneElevation`, `PlanHostSnapshot`, `DimensionCopy*`; `PlanViewRun` не используется.
Changed files: AutoDimensionModule/Services/DimensionCopyPreflight.cs (новый); AutoDimensionModule/Services/DimensionCopyDuplicateDetector.cs (новый);
  AutoDimensionModule/Core/DimensionCopyCoordinator.cs.
Implementation: Preflight без записи: целевая XY-линия = исходная (Z — target CutZ), проверка длины, количества и порядка witness, положительных
  интервалов и каждого сегмента в допусках 0.5 мм. Строится `DimensionCopyPlan.Preview` (создать/уже есть/пропуск по видам).
  Один первичный код причины на цепочку, детализация — в лог. `NewDimension` не вызывается.
Risks / side effects: `DimensionBatch.GetViewValidationError` — единственный критерий пригодности вида; всё остальное — skip.
Tests: DimensionCopyChainTests -> PASS (N=2/N=4, reversed, +1 мм, дубль, segment-only mismatch, Segments.Size==0 + Value).
Revit checks: R01/R03/R05/R15 — NOT RUN.
Commit SHA: не закоммичено
Next ticket: T06
```

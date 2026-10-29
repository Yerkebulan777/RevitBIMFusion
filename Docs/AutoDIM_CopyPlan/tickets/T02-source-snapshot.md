# T02 — Чтение исходных размерных линий и witness

**Тип:** [Required fix] · **Статус:** см. отчёт ниже · **Зависимость:** T00.

## Зачем

`Dimension.References` содержит ссылки на исходные элементы. Передавать их напрямую в другой этаж нельзя: они должны быть заменены геометрически соответствующими ссылками цели.

## Инструкция агенту

1. Сделать read-only `SourceDimensionSnapshot` (предлагаемое имя) для линейных размеров, **принадлежащих** source `ViewPlan`, без удаления/изменения. Проверить distinction `OwnerViewId` vs размер, видимый из primary view. Source dependent запрещён в MVP.
2. Отбирать только `DimensionStyleType.Linear`, `Curve is Line`, `References.Size >= 2`, поддерживаемые `Wall` и `Grid`; всё остальное записывать как `unsupported`.
3. Записать ID/UniqueId, `DimensionType.Id`, XY концов линии, направление/ось, число Revit сегментов, их фактические значения и отдельные последовательные witnesses. Строго различать `Segments.Size == 0` для двух ссылок и многосегментный размер.
4. Для wall witness разрешить `Reference` через геометрию исходного элемента, сохранить plane XY/normal, положение вдоль линии, сторону и профиль исходной стены. Для Grid — исходную curve, координату пересечения и направление. Не полагаться только на стабильную строку `Reference` или `ElementId`.
5. Вычислять **ожидаемые фактические сегменты** по последовательности пересечений граней с осью исходной размерной линии. Сверять с `Dimension.Segments`/`Dimension.Value` в API: для `N` привязок ожидать `N-1` измерительных интервалов, при `N=2` Revit может возвращать `Segments.Size == 0`. Если прочитанные значения расходятся с геометрией — пропуск `source-inconsistent` с диагностикой, а не перенос текста `ValueString` как длины.
6. Проверить чтение нескольких разных face references **одной стены** без дедупликации по host ID, а также `Grid`, который является общим элементом нескольких этажей. Для grids при совпадающем ID исходник и цель всё равно проходят проверку пригодности и фактического принятия ссылки в `target ViewPlan`.
7. Снимки должны быть immutable DTO с примитивами, без `Document`, `Element`, `Face`, `Reference`; живые Revit объекты читать и освобождать в API context. Выдать `unsupported-reference` если конкретная грань не идентифицирована.

## Затрагиваемые файлы

**Существующие (только минимальная read-only переиспользуемая точка):** `AutoDimensionModule/Services/ExistingLinearDimensionPolicy.cs`, `AutoDimensionModule/Services/PlanLineDimensioner.cs`, `AutoDimensionModule/Services/DimensionTextPositions.cs`.

**Новые (предложение):** `AutoDimensionModule/Models/DimensionCopySnapshot.cs`, `AutoDimensionModule/Services/DimensionCopySourceReader.cs`.

## Риски и побочные эффекты

Stable references привязаны к конкретной геометрии, не служат идентификаторами аналогичного этажа. Одна стена может дать несколько witness; нельзя схлопывать их `Distinct(HostId)`. **Эффект:** добавление только API-чтения, существующий Run неизменен.

## Приёмка

- [ ] Снимок воспроизводит XY линию, точные witness/сегменты размеров из R01/R07/R08.
- [ ] Unsupported цепочки не валят всю операцию и не интерпретируются как корректные.
- [ ] Ни одной транзакции записи, число source dimensions до/после равно.

**Проверка в Revit:** диагностировать цепочку с 4 ссылками на двух или более стенах, сравнить snapshot с `Dimension.References` и `Dimension.Segments` в Revit.

## Отчёт

```text
Ticket: T02
Status: DONE (код) / Revit NOT RUN
Code impact: Добавлен read-only `CollectOwnedLinearDimensions` в `ExistingLinearDimensionPolicy` (sibling-метод; `CollectLinearDimensions`,
  `DeleteReplaceableDimensions`, `IsKept` не изменены).
Changed files: AutoDimensionModule/Services/ExistingLinearDimensionPolicy.cs; AutoDimensionModule/Services/DimensionCopySourceReader.cs (новый);
  AutoDimensionModule/Models/DimensionCopyModels.cs (новый); AutoDimensionModule/Core/DimensionCopyTolerances.cs (новый);
  AutoDimensionModule/Services/DimensionCopyGeometry.cs (новый).
Implementation: Только владельческие размеры исходного вида, `DimensionStyleType.Linear`, `Curve is Line`, >= 2 ссылок. Для каждого witness читается
  геометрия ссылки: стена — `GetGeometryObjectFromReference` -> `PlanarFace` (нормаль параллельна линии), координата вдоль линии и смещение по
  нормали от центра грани; Grid — пересечение оси с линией. Снимок — immutable DTO без Document/Element/Face/Reference.
  Сегменты сверяются с фактическими `Dimension.Segments`/`Value`; расхождение = `source-inconsistent`.
  Две грани одной стены не дедуплицируются; hosts дедуплицируются отдельно.
Risks / side effects: Добавлено только чтение. Смещение грани считается по центру UV-коробки: на нестандартных compound-стенах возможен консервативный skip.
Tests: Pure-тесты снимка/сегментов -> PASS (T08). Revit-диагностика цепочки 4 ссылки / Grid -> NOT RUN.
Revit checks: Сравнение снимка с `Dimension.References`/`Segments`, число размеров до/после: NOT RUN.
Commit SHA: не закоммичено
Next ticket: T03
```

# T04 — Реконструкция конкретных целевых граней и новых Reference

**Тип:** [Required fix] · **Статус:** см. отчёт ниже · **Зависимость:** T03.

## Зачем

Совпадение стены не гарантирует совпадения выбранной **стороны/грани**. Даже при правильном host можно получить неправильную цепочку по толщине стены.

## Инструкция агенту

1. Для каждого найденного target host использовать `PlanLineDimensioner.GeometryCache` с **target `CutZ`** и существующий механизм `CollectCandidates`, проверки `DimensionFaceClip`, нормалей, Z, пересечений и `Grid`.
2. Для каждого witness исходника выбрать **ровно одну** target-face с совпадающей геометрической ролью: сторона стены, подписанный plane offset вдоль размерной линии, normal, допустимость пересечения; учитывать две разные грани одной стены. Сравнивать **плоскость грани**, а не только `HostId` или нормаль; нормали могут быть направлены противоположно при геометрически идентичной плоскости.
3. Повторно проверить, что `Reference.ElementId` указывает на ожидаемый target host (для общих `Grid` ID может законно совпадать с source) и что геометрия/тип reference допустимы на целевом виде. Не вызывать существующий `SelectUsableFaces` как безусловный фильтр: он может отбросить исходно требуемую грань. Не подменять неоднозначный выбор «первым по `ElementId`».
4. Из выбранной target-face брать **новый `PickedFace.Reference`**, не использовать source `Reference`/stable string. Зафиксировать фактическую XY координату witness для следующего этапа.
5. Проверить последовательность и уникальность выбранных целевых **граней**, а не только уникальность `ElementId`; разницу источника и цели фиксировать по индексу witness.
6. При `0` кандидатах — `face-not-found`, при нескольких равноценных — `ambiguous-face`, при off-level/off-cut/clip — отдельный диагностический код; если сбой у одной ссылки, **всю цепочку** не передавать к созданию.

## Затрагиваемые файлы

**Существующие зависимости:** `AutoDimensionModule/Services/PlanLineDimensioner.cs`, `AutoDimensionModule/Services/DimensionFacePick.cs`, `AutoDimensionModule/Services/DimensionFaceClip.cs`, `AutoDimensionModule/Services/DimensionReferenceSelection.cs`. Прежде чем менять `CollectCandidates`, выполнить `impact` — он используется также обычным AutoDIM.

**Новые (предложение):** `AutoDimensionModule/Services/DimensionCopyFaceMatcher.cs` и чистые тестируемые геометрические критерии.

## Риски и побочные эффекты

Revit может выдать разные `StableReference` для эквивалентных граней; `ElementId` не различает opposite faces. Текущий `SelectUsableFaces` ориентирован на AutoDIM, а не на сохранение конкретного оригинального witness — без проверки приведёт к подмене. **Эффект:** `Run` не изменять; дополнительные отказы более безопасны, чем ложное копирование.

## Приёмка

- [ ] Для двух сторон одной стены выбраны разные правильные целевые references.
- [ ] Не теряются/не добавляются witness, проверен target CutZ.
- [ ] Wrong-side, near-face, duplicate-face дают skip с причинами, не silent fallback.

**Проверка в Revit:** R04/R07/R08; визуально и по API проверить выносные линии и реальные target-host IDs.

## Отчёт

```text
Ticket: T04
Status: DONE (код) / Revit NOT RUN
Code impact: `PlanLineDimensioner.CollectCandidates` и `GeometryCache` переиспользуются без изменений: обычный Run не затронут.
Changed files: AutoDimensionModule/Services/DimensionCopyFaceMatcher.cs (новый); AutoDimensionModule/Services/DimensionCopyTargetIndex.cs.
Implementation: На каждый witness — ровно одна грань целевой стены: кандидаты `CollectCandidates` с target CutZ, затем фильтр по координате вдоль линии
  и смещению по нормали в 0.5 мм относительно исходного witness (сторона и толщина различаются смещением). 0 кандидатов -> `face-not-found`
  с причиной AutoDIM (thin/level/clip/z/noface), >1 равноценных -> `ambiguous-face`. Grid -> reference из `GetGridReference` и та же проверка
  координаты. Исходный `Reference` не переносится.
Risks / side effects: `SelectUsableFaces` намеренно не применяется как фильтр (может выбросить нужную грань); при сомнении — пропуск.
Tests: Покрыто pure-тестами (разные грани одной стены различаются координатой); прямой face-matcher требует Revit API.
Revit checks: R04/R07/R08 — NOT RUN.
Commit SHA: не закоммичено
Next ticket: T05
```

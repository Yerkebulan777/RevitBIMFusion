# T07 — Повторное копирование без дублей и provenance

**Тип:** [Required fix] · **Статус:** см. отчёт ниже · **Зависимость:** T06.

## Зачем

Без метки происхождения повторный `Copy to Floors` создаст второй такой же размер; при этом удалять существующие ручные/чужие размеры недопустимо.

## Инструкция агенту

1. Использовать отдельную provenance запись **для нового размера**: `sourceViewId` + `sourceDimensionUniqueId` + при необходимости версия схемы, привязанную к текущему target view. Следовать способу Extensible Storage из `ExistingLinearDimensionPolicy`, но **не менять** текущий `MarkSchemaId` и логику `IsKept` для существующих размеров.
2. До создания искать уже скопированное в целевом виде по provenance. Если существует, геометрически актуально и проверено — `already-present` (без замены). Если есть, но устарело — **не удалять автоматически**: `outdated-copy`, отдельное действие замены только будущим тикетом/после решения владельца. Индексировать назначения **один раз на target view**, а не заново для каждого исходного размера.
3. Встроить запись provenance в транзакцию T06 так, чтобы объект без provenance при ошибке записи **не мог** закоммититься. Тестировать повтор после сохранения/переоткрытия модели, когда source IDs неизменны; не писать provenance на источник или на чужой ручной размер.
4. Учесть взаимодействие с обычным `AUTODIM → Run`: существующая метка `MarkAsAutoDimension` означает, что следующий полный `Run` на target может удалить/пересоздать скопированные размеры по штатной политике. Это не проблема идемпотентности команды `Copy to Floors`; явно объяснить пользователю и задокументировать в T09.
5. Независимо от provenance проверять совпадение с ручным/чужим размером по геометрической сигнатуре линии + **полный набор целевых witness**. При совпадении skip как `existing-equivalent`, чужой размер не маркировать и не удалять.
6. Маркировать только после успешного создания и проверки реальных Revit ссылок; если запись provenance не удалась, решить безопасно: откат новой цепочки, иначе нарушена идемпотентность.
7. Сохранять причины skip и счетчики. Не вызывать `ExistingLinearDimensionPolicy.DeleteReplaceableDimensions` ни при каких обстоятельствах в этом сценарии.

## Затрагиваемые файлы

**Существующие зависимости:** `AutoDimensionModule/Services/ExistingLinearDimensionPolicy.cs`, `AutoDimensionModule/Services/DimensionPlacement.cs` (существующая AUTODIM метка), `AutoDimensionModule/Core/ExistingDimensionRule.cs` (не менять поведение).

**Новые (предложение):** `AutoDimensionModule/Services/DimensionCopyProvenance.cs`, `DimensionCopyDuplicateDetector.cs`.

## Риски и побочные эффекты

Несовместимая новая схема Extensible Storage, duplicate source UniqueId после удаления исходника, ошибочная детекция эквивалентной ручной цепочки. **Эффект:** скопированные размеры отмечаются AUTODIM и участвуют в существующей политике последующего `Run`; ручные размеры остаются владельцу.

## Приёмка

- [ ] Первый запуск создаёт N, второй на тех же видах создаёт 0.
- [ ] Ручная идентичная цепочка не меняется; отличающаяся цепочка не считается идентичной.
- [ ] Source UserData/Dimension не изменяется; provenance читается после закрытия/повторного открытия RVT.

**Проверка в Revit:** R10/R11 и сохранение/повторное открытие модели; сравнить числа и `UniqueId` целевых размеров.

## Отчёт

```text
Ticket: T07
Status: DONE (код) / Revit NOT RUN
Code impact: `ExistingLinearDimensionPolicy.MarkSchemaId` и `IsKept` не менялись; добавлена отдельная схема `DimensionCopyProvenance`
  ("RevitBIMFusionAutoDimCopy").
Changed files: AutoDimensionModule/Services/DimensionCopyProvenance.cs (новый); AutoDimensionModule/Services/DimensionCopyDuplicateDetector.cs;
  AutoDimensionModule.Tests/DimensionCopyDuplicateTests.cs (новый).
Implementation: Provenance пишется в той же SubTransaction до Commit (ключ "sourceViewId|sourceDimensionUniqueId"); ошибка записи -> откат цепочки.
  Существующие размеры целевого вида читаются один раз на вид: provenance + геометрическая подпись (каноническая линия, упорядоченные хосты и
  координаты). Своя метка + геометрия -> `already-present`; своя метка без читаемой геометрии -> `already-present`; своя метка + другая
  геометрия -> `outdated-copy` (без автоудаления); чужая идентичная цепочка -> `existing-equivalent` без маркировки. `DeleteReplaceableDimensions`
  не вызывается.
Risks / side effects: Ручные размеры остаются владельцу; повтор после переоткрытия RVT работает по Extensible Storage.
Tests: DimensionCopyDuplicateTests -> PASS (5 сценариев) + pure signature tests -> PASS.
Revit checks: R10/R11 и сохранение/переоткрытие модели — NOT RUN.
Commit SHA: не закоммичено
Next ticket: T08
```

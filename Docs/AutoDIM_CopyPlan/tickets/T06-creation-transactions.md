# T06 — Создание размеров со строгой проверкой и транзакциями

**Тип:** [Required fix] · **Статус:** см. отчёт ниже · **Зависимость:** T05.

## Зачем

Обычный `PlanLineDimensioner.TryCreateDimension` имеет fallback с исключением привязки. В задаче точного переноса это критическая ошибка результата, даже если `NewDimension` вернул объект.

## Инструкция агенту

1. Выполнять создание только внутри существующего **Revit API context**. Организовать отдельную транзакцию/группу **на каждый target view** в стиле репозитория; WPF уже закрыто.
2. Реализовать **отдельный строгий путь** поверх существующего `RevitUtils/Helpers/DimensionHelper.CreateDimension` и `DimensionType` source. **Не вызывать `PlanLineDimensioner.TryCreateDimension` напрямую** для переноса: у него fallback удаляет одну ссылку и может вернуть укороченную цепочку. Не изменять fallback для обычного `DimensionPlacement.CreateDimensionsInOrder`.
3. На каждую цепочку открывать `SubTransaction` внутри транзакции target view: создать ровно с исходным списком target references → прочитать результаты → только после проверок зафиксировать вложенную транзакцию. Если частичный/некорректный размер или Revit принимает меньше ссылок — `RollBack()` цепочки. При непредвиденном исключении откатить **весь target view**, остальные целевые виды продолжать по решению T00.
4. Для двух ссылок учитывать `Segments.Size == 0` как **один геометрический интервал**; для N>2 проверить `N-1` интервалов и каждый `DimensionSegment.Value` с исходной геометрией, не по округлённому отображению. После `Commit()` повторно проверить количество целевых размеров и ожидаемые host ID; не помечать результат `created`, если API не подтвердил сохранение.
5. Для каждой готовой цепочки создать новый `Dimension` с target `Reference` в исходном порядке. Сразу повторно прочитать `Dimension.References`/`Segments`/`Curve` и сравнить **точные геометрические признаки** с preflight.
6. При отказе/выпадении ссылки удалить/откатить только невалидный вновь созданный размер через `SubTransaction`; **никогда** не оставлять размер с уменьшенным числом ссылок. Если создание вызвало непредвиденное исключение, rollback **целевого вида** (затем следующий вид — по политике T00).
7. Только после успешной геометрической проверки применить `ExistingLinearDimensionPolicy.MarkAsAutoDimension`; запись отдельной provenance-метки подключить в T07 **в той же `SubTransaction` перед Commit**. До завершения T07 не считать идемпотентность готовой. Источник и существующие target dimensions не трогать. Не запускать глобальный `DimensionTextLayoutSession.CalculateTextLayout`, который может изменить оригинальную раскладку.
8. Итог `DimensionCopyResult` должен различать `created`, `partial-with-skips`, `failed-rolled-back`; краткое сообщение по Revit UI и подробный лог.

## Затрагиваемые файлы

**Существующие зависимости:** `AutoDimensionModule/Services/PlanLineDimensioner.cs`, `AutoDimensionModule/Services/DimensionPlacement.cs`, `RevitUtils/Helpers/DimensionHelper.cs`, `AutoDimensionModule/Services/ExistingLinearDimensionPolicy.cs`, `AutoDimensionModule/Core/PlanDimensionCoordinator.cs` (паттерн групповых TX — чтение, не вызов).

**Новые (предложение):** `AutoDimensionModule/Core/DimensionCopyCoordinator.cs`, `AutoDimensionModule/Services/DimensionCopyCreator.cs`.

## Риски и побочные эффекты

Потерянная reference при fallback, неверная вложенность транзакций, Revit failure handling, ошибки `NewDimension`, сохранение маркировки после отката. **Эффект:** создаются только новые размеры, но `Run` на целевом виде в дальнейшем может закономерно удалять AUTODIM-помеченные результаты; не обещать независимость от обычного Run.

## Приёмка

- [ ] Ни один созданный размер не содержит меньше source witness.
- [ ] После исключения один целевой вид откатывается, source/чужие размеры неизменны.
- [ ] Существующий `DimensionPlacement.CreateDimensionsInOrder` работает как прежде.

**Проверка в Revit:** R01/R05/R08/R14; проверить фактический `Dimension.References` после commit, число сегментов и undo history.

## Отчёт

```text
Ticket: T06
Status: DONE (код) / Revit NOT RUN
Code impact: `DimensionHelper.CreateDimension` и `MarkAsAutoDimension` — вызовы; `PlanLineDimensioner.TryCreateDimension` НЕ вызывается, его fallback
  не изменялся; `DimensionPlacement` не изменялся.
Changed files: AutoDimensionModule/Services/DimensionCopyCreator.cs (новый); AutoDimensionModule/Core/DimensionCopyCoordinator.cs.
Implementation: Transaction на целевой вид + SubTransaction на цепочку. До `NewDimension` — только полный список target references, без leave-one-out.
  Сразу после создания (внутри подтранзакции, после Regenerate) проверяются число и целевые ElementId принятых ссылок, XY линии, порядок и
  координаты witness, фактические сегменты/Value. Метка AUTODIM и provenance пишутся только при полном совпадении, затем Commit; иначе
  RollBack подтранзакции (`rejected`). Неожиданное исключение откатывает транзакцию целевого вида, остальные виды продолжаются.
Risks / side effects: Известный отказ Grid в первом прогоне — повтор со ссылкой элемента оси, принимается только при полном составе привязок.
  Скопированные размеры помечены AUTODIM: последующий полный Run на цели может их перестроить (задокументировано).
Tests: Сборки R19/R23/R24/R25/R26 -warnaserror -> PASS. Revit-проверка фактических `Dimension.References` -> NOT RUN.
Revit checks: R01/R05/R08/R14 — NOT RUN.
Commit SHA: не закоммичено
Next ticket: T07
```

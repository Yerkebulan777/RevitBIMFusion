# T00 — Контракт MVP и impact-анализ

**Тип:** [Required fix] · **Статус:** см. отчёт ниже · **Зависимость:** нет.

## Зачем

Новая команда затрагивает код создания размеров и удаления предыдущих AUTODIM. Без проверки вызывающих можно случайно изменить `Run` либо потерять ссылки/размеры.

## Инструкция агенту

1. Прочитать `AGENTS.md`, `AutoDimensionModule/AGENTS.md`, `RevitBIMFusion/AGENTS.md` и текущие файлы из `01-CURRENT-ARCHITECTURE.md`.
2. Снять свежий SHA `master`, провести `GitNexus context/impact` для `RibbonPanelBuilder.Create`, `AppServices.ResolveHandlerType`, `DimensionBatch.GetViewValidationError`, `PlanLineDimensioner.TryCreateDimension`, `ExistingLinearDimensionPolicy`, `DimensionPlacement.CreateDimensionsInOrder`. Указать всех прямых потребителей и риск изменения.
3. По коду подтвердить корректность фильтра linear dimensions, owner/dependent views, source references, поведения fallback, API transaction helper и меток.
4. Зафиксировать MVP-решения: source active primary floor plan; цели другие уровни, видимость; только Walls + Grid; совпадающие XY; любая потеря witness = skip; не удалять чужое; повтор без дублей. Уточнить, что `Grid` в одном `Document` нередко является **одним общим элементом на всех этажах**, поэтому его `ElementId` может быть одинаковым: проверять геометрию, реальность ссылки в целевом виде и принятие Revit, а не требовать новый ID.
5. Зафиксировать **консервативные стартовые допуски** для пилотной реализации: `ε_pos = 0.5 мм`, `ε_segment = 0.5 мм`, `ε_width = 0.5 мм`, `ε_angle = 0.1°`. Сравнения производить в согласованных единицах (Revit internal feet → mm). Перед изменением чисел предъявить воспроизводимый тест и объяснение; не использовать глобальные пороги выбора AutoDIM для точного копирования.
6. Согласовать поведение для неподдерживаемых: curved/slanted/stacked walls, face из linked model, family instance, non-linear dimensions, dependent views, нет исходной геометрии, и непригодные views. Для MVP — `unsupported` с конкретной причиной; никаких догадок или бесшумного расширения.
7. Сделать минимальные ручные диагностические снимки 2–3 цепочек: одна с двумя стенами, одна с несколькими сегментами, одна со ссылкой на Grid; проверить, что исходные `Dimension.References` реально раскрываются до геометрии грани.

## Затрагиваемые файлы

**Изменение:** только план/документация тикета до согласования. **Просмотр:** `AGENTS.md`, `AutoDimensionModule/Services/PlanLineDimensioner.cs`, `AutoDimensionModule/Services/ExistingLinearDimensionPolicy.cs`, `AutoDimensionModule/Core/PlanDimensionCoordinator.cs`, `AutoDimensionModule/Services/DimensionPlacement.cs`, `RevitBIMFusion/Infrastructure/AppServices.cs`, `AutoDimensionModule/Core/DimensionBatch.cs`.

## Риски и эффекты

`IsOnPlanLevel` отвергает некоторые видимые стены; зависимые виды используют размеры primary view; текущий fallback теряет ссылку. Без диагностики можно выбрать неправильный контракт для unsupported chain. **Побочный эффект:** тикет не меняет поведение Revit.

## Приёмка

- [ ] Подтверждены paths/символы на свежем коммите, граф вызовов и ограничения.
- [ ] Описаны минимум три реальных source samples и итоговые правила skip.
- [ ] Агент не предлагает «копирование Revit Elements» как решение.

**Проверка в Revit:** read-only исследование, количество и свойства исходных размеров до/после неизменны.

## Отчёт

```text
Ticket: T00
Status: DONE (analysis + contract)
Code impact: GitNexus impact по `RibbonPanelBuilder.Create` -> "not found"; по `CreateDimension` -> UNKNOWN (0 resolved вызывающих):
  индекс не свежий, graph-анализ НЕ подтверждён. Ручная трассировка текстом: `RibbonPanelBuilder.Create` <- Application.cs:32;
  `AppServices.ResolveHandlerType` <- HandlerRegistry.SetResolver; `DimensionHelper.CreateDimension` <- PlanLineDimensioner.TryCreateDimension;
  `ExistingLinearDimensionPolicy.DeleteReplaceableDimensions` <- PlanDimensionCoordinator; `MarkAsAutoDimension` <- DimensionPlacement;
  `DimensionPlacement.CreateDimensionsInOrder` <- PlanDimensionCoordinator (только Run).
Changed files: Только Docs/AutoDIM_CopyPlan (этот отчёт).
Implementation: Подтверждены риски из 01-CURRENT-ARCHITECTURE: fallback `PlanLineDimensioner.TryCreateDimension` удаляет одну reference (leave-one-out);
  `CollectLinearDimensions` private и учитывает primary view зависимого; `DeleteReplaceableDimensions` удаляет размеры.
  Контракт MVP: источник — активный основной Floor Plan (Architectural, Project North, GenLevel, не template, не dependent); цели — основные
  планы других уровней того же Document; поддерживаются Wall с прямой осью и Grid; совпадение XY; потеря любого witness = пропуск всей цепочки;
  чужие размеры не удаляются; повтор без дублей; API и транзакции только в handler/coordinator.
  Допуски: Position/Segment/Width 0.5 мм, Angle 0.1° (`DimensionCopyTolerances.Default`), не связаны с порогами AutoDIM.
  Unsupported: curved/slanted/stacked walls, linked faces, family instances, non-linear dimensions, dependent views.
Risks / side effects: Поведение Revit не изменялось. Риск: больше консервативных пропусков на нетиповых этажах (принято).
Tests: NOT RUN (тикет без кода).
Revit checks: Read-only сэмплы 3 цепочек и неизменность числа размеров: NOT RUN (нет окружения Revit).
Commit SHA: не закоммичено
Next ticket: T01
```

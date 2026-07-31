# ADR-0001: Углубить perimeter analysis без изменения production-поведения

- Статус: Accepted
- Дата: 2026-07-31

## Контекст

Поиск периметра использует flood-fill grid, topology shell, debug facade contour и production dimension chains. Наружное evidence и fallback-политика распределены между несколькими modules. `PerimeterFindResult` раскрывает raw grid/topology, а чистая contour-геометрия находится в Revit adapter.

Архитектурный аудит рекомендовал:

- вынести чистое построение contour;
- перенести post-tessellation selection в чистый module;
- централизовать exterior evidence;
- заменить shallow result семантическим analysis result.

Одновременно production-размеры намеренно не поддерживают кривые стены и исторически используют grid evidence с centroid fallback.

## Решение

Реализовать все четыре deepening-направления, сохранив внешнее production-поведение:

- production dimension chains создаются только для `LocationCurve.Line`;
- grid evidence остаётся первым источником стороны production;
- centroid остаётся production fallback;
- topology shell используется для selection и debug contour, но не становится обязательным для production;
- raw `GridFloodFill` и `TopologyBuildResult` скрываются за `PerimeterAnalysisResult`;
- проект `AutoDimensionTopology.Tests` и его запись в solution удаляются как неактуальные;
- новые автоматические тесты не добавляются;
- сборки R19/R23/R26 и ручная Revit-приёмка остаются обязательными воротами.

Это решение отменяет более ранние требования perimeter-specs о сохранении и расширении
`AutoDimensionTopology.Tests`.

## Последствия

Положительные:

- exterior sampling имеет одну implementation;
- чистая contour-геометрия получает locality в `AutoDimensionTopology`;
- coordinator не знает о grid/topology engines;
- fallback и диагностика принадлежат perimeter analysis.

Отрицательные:

- рефакторинг затрагивает finder, grid, clustering, debug и production seams одновременно;
- удаление topology-тестов убирает автоматическую regression-защиту planar graph, provenance и fallback;
- ручная Revit-приёмка становится обязательной;
- production curved dimensions остаются отдельной будущей задачей.

## Отвергнутые варианты

**Сделать topology единственным источником production outward.** Отвергнуто, поскольку это меняет утверждённое production-поведение и одновременно расширяет scope до криволинейных dimensions.

**Оставить raw grid/topology в result.** Отвергнуто как shallow interface, вынуждающий consumers воспроизводить null/fallback state.

**Разбить каждый geometry helper в отдельный module.** Отвергнуто: такие modules были бы shallow и ухудшили locality.

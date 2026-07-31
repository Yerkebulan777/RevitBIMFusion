# Упрощение архитектуры периметра

## Цель

Убрать две подтверждённые причины архитектурного friction:

- duplicated sampling наружной области;
- чистую 2D-математику фасадного контура внутри Revit-зависимого класса.

Внешнее поведение команды не меняется.

Эта спецификация заменяет более ранние требования о сохранении
`AutoDimensionTopology.Tests`: по решению пользователя весь test project удаляется без замены.

## Ограничения

- Production-размеры создаются только для прямолинейных стен.
- Production определяет сторону через grid evidence, затем через centroid fallback.
- Topology используется для выбора стен и debug-контура, но не обязателен для production.
- Debug fallback сохраняется: фасадный контур → осевой контур → независимые production-линии.
- Тесселляция, grid и topology выполняются по одному разу.
- Числовые пороги и внешние геометрические зависимости не меняются.
- Поддерживаются `net47`, `net48` и `net8.0-windows`.
- Новые автоматические тесты не добавляются.

## Текущие проблемы

`PerimeterElementFinder.IsSegmentOutside` и `GridFloodFill.VoteOutsideSide`
независимо вычисляют точки проб. Их совпадение является скрытым условием корректности.

`PerimeterContourBuilder` одновременно получает Revit-фасады и выполняет:

- объединение коллинеарных сторон;
- пересечение соседних опорных линий;
- построение углов;
- проверку замыкания и самопересечений.

Последние операции не зависят от Revit API.

## Решение

```text
Revit elements
    → PerimeterElementFinder
        → tessellated footprints
        → GridFloodFill
        → TopologyBuilder
        → PerimeterFindResult(Elements, Grid, Topology)

debug:
PerimeterFindResult.Topology
    → PerimeterContourBuilder
        → Revit facade support lines
        → PlanarContourBuilder
        → Revit Line

production:
PerimeterFindResult.Elements + Grid
    → existing clustering and dimension pipeline
```

`PerimeterFindResult` остаётся небольшим неизменяемым DTO. Selection policy остаётся
в `PerimeterElementFinder`; отдельный `PerimeterShellAnalyzer` не создаётся.

### Единый exterior sampling

`GridFloodFill` получает одну операцию классификации сегмента по наружным пробам.
Она владеет:

- расчётом `ProbeOffset`;
- количеством и положением проб;
- обработкой точечного footprint;
- проверкой обеих сторон сегмента.

`PerimeterElementFinder` вызывает эту операцию вместо собственного цикла.
`VoteOutsideSide` использует тот же внутренний sampling. Существующий centroid fallback
не меняется.

### Чистый PlanarContourBuilder

Новый класс в `AutoDimensionTopology` получает упорядоченные опорные стороны:

- точку линии;
- нормализованное направление;
- начальную и конечную точки graph edge.

Он объединяет соседние коллинеарные стороны, вычисляет углы, создаёт замкнутые
2D-сегменты и проверяет результат.

`PerimeterContourBuilder` остаётся Revit adapter:

- для прямой стены получает фасадную грань или `axis ± Width / 2`;
- для хорды кривой стены строит локальную линию через midpoint со смещением `Width / 2`;
- передаёт опорные стороны в `PlanarContourBuilder`;
- преобразует готовые 2D-сегменты в Revit `Line`.

Тот же чистый builder используется для фасадного и осевого вариантов.

## Fallback

| Состояние | Результат |
|-----------|-----------|
| Геометрия отсутствует | существующий `DimensionResult.Failure` |
| Topology input меньше трёх сегментов | flood fallback |
| Внешний цикл отсутствует | flood selection и независимые debug-линии |
| Revit-фасад недоступен | `axis ± Width / 2` |
| Фасадный контур невалиден | осевой контур |
| Осевой контур невалиден | независимые production-линии |
| Revit отклонил линию | rollback `SubTransaction` |

## Порядок реализации

1. Перенести segment sampling в `GridFloodFill`.
2. Перевести finder и production voting на общую реализацию.
3. Вынести merge, corners и validation в `PlanarContourBuilder`.
4. Оставить в `PerimeterContourBuilder` только Revit-specific работу и conversion.
5. Удалить `AutoDimensionTopology.Tests` и запись проекта из solution.
6. Обновить актуальную документацию.

Каждый этап должен компилироваться и сохранять fallback-поведение.

## Проверка

```powershell
dotnet format whitespace RevitBIMFusion.sln --verify-no-changes --no-restore
dotnet build RevitBIMFusion.sln -c Debug.R19
dotnet build RevitBIMFusion.sln -c Debug.R23
dotnet build RevitBIMFusion.sln -c Debug.R26
git diff --check
```

После удаления тестового проекта автоматическая regression-проверка topology отсутствует.
Ручная Revit-приёмка обязательна:

- сложная криволинейная форма выбирает только внешний корпус;
- красный фасадный контур замкнут;
- внутренние стены отсутствуют в selection и contour;
- production-цепочки прямых стен не изменились;
- кривые стены не создают production dimensions.

## Не входит в задачу

- `PerimeterShellAnalyzer`;
- behavior-rich `PerimeterAnalysisResult`;
- отдельный `PerimeterAnalysisStats`;
- production-размеры по дугам и сплайнам;
- Alpha Shapes и новые geometry packages;
- изменение RoomDimension pipeline.

## Критерии приёмки

- Segment sampling имеет одну реализацию.
- Чистая contour-математика не зависит от Revit API.
- Finder остаётся владельцем topology selection policy.
- `PerimeterFindResult` содержит только `Elements`, `Grid` и `Topology`.
- Production и debug fallback сохраняют прежний порядок.
- `AutoDimensionTopology.Tests` удалён из filesystem и solution.
- Сборки R19, R23 и R26 проходят.

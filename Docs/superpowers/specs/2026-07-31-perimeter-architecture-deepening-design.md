# Дизайн углубления архитектуры периметра

## Цель

Углубить модули поиска и визуализации периметра так, чтобы:

- наружное evidence вычислялось в одном месте;
- чистая 2D-математика выполнялась без Revit API;
- provenance тесселированных хорд и fallback-политика находились на тестируемом чистом пути;
- coordinator и downstream-модули не зависели от raw `GridFloodFill` и `TopologyBuildResult`;
- внешнее поведение команды не изменилось.

Рефакторинг охватывает все четыре направления архитектурного отчёта:

1. чистое построение фасадного контура;
2. post-tessellation chord-to-selection policy;
3. единый module наружного evidence;
4. семантический результат анализа вместо data bag.

Эта спецификация заменяет требования о сохранении и расширении
`AutoDimensionTopology.Tests` из более ранних perimeter-specs: итоговое решение пользователя —
удалить весь test project без замены.

## Ограничения

- Production-размеры создаются только для прямолинейных стен.
- Production-приоритет определения стороны сохраняется: grid evidence, затем centroid fallback.
- Topology не становится обязательным источником production-размеров.
- Debug-приоритет сохраняется: фасадный contour, осевой contour, независимые production-линии.
- Тесселляция каждой Revit-кривой выполняется один раз.
- Topology строится один раз и переиспользуется.
- Весь проект `AutoDimensionTopology.Tests` удаляется по явному решению пользователя.
- Запись `AutoDimensionTopology.Tests` удаляется из `RevitBIMFusion.sln`.
- Новые автоматические тесты не добавляются.
- Не добавляются внешние геометрические зависимости.
- Сохраняется единый C#-синтаксис для `net47`, `net48` и `net8.0`.

## Текущее архитектурное friction

### Наружное evidence

Правила sampling распределены между:

- `PerimeterElementFinder.IsSegmentOutside`;
- `GridFloodFill.VoteOutsideSide`;
- callback для `TopologyOutsideProbe`;
- `WallCollinearClusterer`;
- `PerimeterDimensionService.ResolveOutwardAxis`.

Корректность держится на неформальном требовании, что все consumers используют одинаковые точки и offset.

### Чистая геометрия в Revit adapter

`PerimeterContourBuilder` одновременно:

- получает Revit-грани;
- смещает хорды кривых стен;
- объединяет опорные линии;
- пересекает соседние стороны;
- проверяет замыкание и самопересечения;
- строит осевой fallback.

Последние пять обязанностей не зависят от Revit API, но находятся вне чистого module.

### Post-tessellation policy

`PerimeterElementFinder` одновременно извлекает Revit-геометрию, создаёт topology input, запускает topology и сопоставляет выбранные `SourceId` обратно с `Element`.

### Shallow result

`PerimeterFindResult` раскрывает mutable `List<Element>`, raw `GridFloodFill`, raw `TopologyBuildResult` и отдельные счётчики. Coordinator сразу распаковывает этот interface, а debug и production получают разные части одного состояния.

## Целевая архитектура

```text
Revit elements
    → PerimeterElementFinder adapter
        → source-tagged tessellated footprints
        → GridFloodFill exterior evidence
        → PerimeterShellAnalyzer
            → TopologyBuilder
            → selected source ids / flood fallback
        → PerimeterAnalysisResult
            → selected elements
            → semantic shell
            → exterior evidence behavior
            → diagnostics

PerimeterAnalysisResult
    ├→ production dimensions
    │    → grid evidence → centroid fallback
    └→ debug contour
         → PerimeterContourBuilder adapter
             → Revit facade evidence
             → PlanarContourBuilder
                 → merge / corners / validation
             → Revit Line conversion
```

## Deep module: наружное evidence

`GridFloodFill` поглощает общие правила проб:

- вычисление `ProbeOffset`;
- единый sampling отрезка по длине;
- классификацию сегмента как flood-кандидата;
- голосование за ориентированную сторону;
- point/segment Outside-запросы для topology.

`PerimeterElementFinder` больше не реализует собственный цикл sampling. `WallCollinearClusterer` и `PerimeterDimensionService` не получают raw grid; они используют поведение `PerimeterAnalysisResult`, делегирующее в один deep evidence module.

Для криволинейной стены production-голосование остаётся прежним: оно не создаёт dimension-цепочку и не меняет production-результат. Debug получает наружную ориентацию из semantic shell.

## Deep module: PerimeterShellAnalyzer

Новый чистый module в `AutoDimensionTopology` принимает source-tagged хорды и `TopologyOutsideProbe`.

Он владеет post-tessellation policy:

1. запускает `TopologyBuilder`;
2. получает внешний цикл;
3. возвращает уникальные выбранные `SourceId`;
4. при отсутствии цикла возвращает flood-кандидаты как явный fallback outcome;
5. формирует semantic shell и topology diagnostics.

`TopologyBuilder` сохраняется как deep facade над `PlanarGraphBuilder` и `TopologyFaceFinder`. Новый module не дублирует planar-алгоритмы, а скрывает policy, которая сейчас протекает в Revit adapter.

## Deep module: PlanarContourBuilder

Новый чистый module в `AutoDimensionTopology` получает упорядоченные опорные стороны semantic shell.

Каждая сторона содержит:

- `SourceId`;
- точку опорной линии;
- нормализованное направление;
- начальную и конечную точки graph edge.

Module выполняет:

1. объединение соседних коллинеарных сторон;
2. пересечение соседних опорных линий;
3. построение последовательности углов;
4. удаление вырожденных сторон;
5. проверку замыкания;
6. проверку самопересечений;
7. возврат semantic contour outcome.

Он используется двумя путями:

- facade support lines;
- axis support lines.

`PerimeterContourBuilder` остаётся Revit adapter. Он определяет facade evidence:

- для прямой стены — реальная Revit-грань или `axis ± Width / 2`;
- для хорды кривой стены — midpoint, локальная наружная нормаль и `Width / 2`.

Затем adapter передаёт опорные стороны в `PlanarContourBuilder` и преобразует результат в Revit `Line`.

## Deep module: PerimeterAnalysisResult

`PerimeterFindResult` заменяется семантическим `PerimeterAnalysisResult`.

Его interface содержит только данные и поведение, необходимые consumers:

- неизменяемую коллекцию выбранных элементов;
- semantic perimeter shell;
- агрегированную диагностику;
- операции получения наружного evidence для production-кластеризации и dimension placement;
- состояние доступности fallback.

Raw `GridFloodFill` и raw `TopologyBuildResult` остаются implementation details. Coordinator передаёт один analysis result в production или debug, не распаковывая engines.

Результат владеет согласованным null/fallback state:

- нет геометрии;
- grid доступен, shell отсутствует;
- shell найден;
- facade contour построен;
- использован axis fallback;
- использованы независимые production-линии.

## Data flow

### Поиск

1. Adapter тесселирует `LocationCurve`.
2. Для каждой хорды сохраняются `SourceId`, координаты, `HalfWidth` и ссылка на исходный `Element`.
3. Grid строится по всем footprints.
4. Grid формирует flood evidence единым sampling.
5. Стеновые хорды передаются в `PerimeterShellAnalyzer`.
6. Analyzer выбирает topology shell или явный flood fallback.
7. Adapter сопоставляет выбранные `SourceId` обратно с Revit elements.
8. Создаётся `PerimeterAnalysisResult`.

### Debug

1. `PerimeterContourBuilder` получает semantic shell из analysis result.
2. Revit adapter разрешает facade support lines.
3. `PlanarContourBuilder` строит и проверяет фасадный contour.
4. При отказе тот же module строит осевой contour.
5. При повторном отказе `PerimeterDimensionService` рисует независимые production-линии.

### Production

1. `WallCollinearClusterer` получает выбранные элементы и exterior evidence behavior из analysis result.
2. Сторона прямой стены определяется тем же grid sampling.
3. При нулевом голосовании используется существующий centroid fallback.
4. `PerimeterDimensionService` создаёт прежние dimension-цепочки только для `Line`.

## Ошибки и fallback

| Состояние | Результат |
|-----------|-----------|
| Геометрия не собрана | `DimensionResult.Failure`, как сейчас |
| Topology input содержит меньше трёх сегментов | явный flood fallback |
| Внешний topology-цикл отсутствует | выбранные flood-кандидаты, debug production-lines fallback |
| Revit facade evidence недоступно | `axis ± Width / 2` |
| Фасадный contour невалиден | осевой contour |
| Осевой contour невалиден | независимые production-линии |
| Revit отклонил сторону contour | rollback всей `SubTransaction` |

Fallback outcome сохраняется в единой диагностике; consumers не конструируют пустые вложенные stats вручную.

## Диагностика

`PerimeterAnalysisStats` объединяет:

- количество исходных стен и хорд;
- flood-кандидаты;
- выбранные exterior walls;
- `TopologyStats`;
- facade-axis fallbacks;
- выбранный geometry outcome.

Логи сохраняют существующие ключевые поля и формулировки шага 1/1c, чтобы не ломать ручную диагностику.

## Производительность

- Один проход Revit-тесселляции.
- Один grid.
- Один topology build.
- `SourceId` сопоставляется через hash-based lookup.
- Facade evidence вычисляется только для рёбер выбранного shell.
- Чистый contour module работает линейно после получения упорядоченных shell edges, кроме проверки самопересечений `O(n²)`, как в текущей implementation.

## Проверка

Проект `AutoDimensionTopology.Tests` и все содержащиеся в нём тесты удаляются как неактуальные.
После удаления автоматическая regression-проверка topology отсутствует; обязательными воротами
остаются форматирование, три сборки и ручная Revit-приёмка.

Обязательные проверки после каждого implementation-пакета:

```powershell
dotnet format whitespace RevitBIMFusion.sln --verify-no-changes --no-restore
dotnet build RevitBIMFusion.sln -c Debug.R19
dotnet build RevitBIMFusion.sln -c Debug.R23
dotnet build RevitBIMFusion.sln -c Debug.R26
git diff --check
```

Ручная приёмка:

- сложная криволинейная форма выбирает только внешний корпус;
- красный facade contour замкнут;
- внутренние стены отсутствуют в selection и contour;
- production-цепочки для прямых стен не изменились;
- кривые стены не создают production dimensions.

## Порядок реализации

1. Углубить `GridFloodFill` и удалить duplicated sampling.
2. Добавить чистый `PerimeterShellAnalyzer`.
3. Добавить чистый `PlanarContourBuilder`.
4. Превратить `PerimeterFindResult` в `PerimeterAnalysisResult`.
5. Перевести coordinator, clustering, production и debug consumers.
6. Удалить obsolete DTO и Revit-зависимую чистую геометрию.
7. Удалить `AutoDimensionTopology.Tests` и его запись из solution.
8. Обновить документацию и выполнить полную проверку.

Каждый этап должен компилироваться и сохранять fallback-поведение.

## Не входит в задачу

- Production-размеры по дугам и сплайнам.
- Alpha Shapes, polygon boolean и новые geometry packages.
- Изменение grid resolution или существующих числовых порогов.
- Изменение RoomDimension pipeline.
- Автоматические тесты взамен удалённого проекта.

## Критерии приёмки

- Raw `GridFloodFill` и `TopologyBuildResult` не проходят через coordinator.
- Sampling наружного evidence имеет одну implementation.
- Post-tessellation selection находится в чистом module.
- Merge/corners/validation facade contour находятся в чистом module.
- Revit adapter содержит только Revit face/chord resolution и conversion.
- Production и debug fallback сохраняют утверждённый порядок.
- Проект `AutoDimensionTopology.Tests` полностью удалён из filesystem и solution.
- Три Revit-конфигурации проходят.
- Рабочее дерево не содержит незапланированных изменений.

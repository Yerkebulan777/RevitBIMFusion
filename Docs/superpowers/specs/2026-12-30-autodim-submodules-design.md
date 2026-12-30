# AutoDIM: подмодули и один этап помещения

Дата: 2026-12-30. Статус: ждёт согласования.

## Зачем

Алгоритм должен читаться по частям: около 140 файлов лежат по техническим слоям (`Core`, `Services`, `Models`), а этапы помещения 04–08 раздроблены, хотя по отдельности не отключаются.

**Цель:** подмодули по темам, один этап вместо 04–08, общий код — в одном месте.
**Не цель:** менять расчёты, пороги, построенные размеры и копирование на этажи; разрезать крупные файлы.

## Подходы

| Подход                                     | Что даёт                                   | Цена                            |
| ------------------------------------------ | ------------------------------------------ | ------------------------------- |
| **A. Папки по темам + один этап** (выбран) | Видно, где что лежит; меньше связки этапов | Крупные файлы остаются крупными |
| B. A + разрезать крупные файлы             | Читать ещё легче                           | Дифф намного труднее проверить  |
| C. Только один этап                        | Минимальный дифф                           | Подмодулей нет                  |

Отдельные проекты на подмодуль отброшены: усложняют сборку под пять конфигураций Revit.

## Подмодули

Namespace совпадает с папкой (`AutoDimensionModule.<Папка>`), `using` — явные, чтобы было видно зависимости. Имена `Lines`, `Dimensions`, `Pipeline` выбраны, потому что `DimLine`, `Dimension` и `Run` перекрыли бы одноимённые типы. `Core/`, `Services/`, `Models/` исчезают, `Ui/` не меняется.

В `Pipeline/` — только ход прогона. Общие структуры данных лежат в `Lines/`, иначе остальные папки ссылались бы на `Pipeline`, а он — на них.

| Папка         | Что в ней                                                                                                                                                                                                                                                                                                                  |
| ------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Pipeline/`   | `PlanDimensionCoordinator`, `DimensionBatch`, `DimensionRunState`, `DimensionRunProfile`, `DimensionResult`, `RunCompletion`, `PlanViewRun`, `PlanHostSnapshot`, `DimensionCategoryVisibility`, `DimStyleToggle`, `ExistingDimensionRule`, `ExistingLinearDimensionPolicy`, `DimensionReferencePairs`                      |
| `Settings/`   | `DimensionAlgorithmSettings`, `DimensionSettingsCatalog`, `DimensionThresholds`, `DimensionVisibility`, `DimLineStyles`, `DimLineStyleNames`                                                                                                                                                                               |
| `Journal/`    | `DimLineJournal`, `DimLineLogText`, `DimLineSnapshots`                                                                                                                                                                                                                                                                     |
| `Lines/`      | `DimensionModels`, `AxisSpan`, `RunLines`, `PlanXyIndex`, `TraceIds`, `BoundaryWeight`, `BoundaryWeightResolver`, `DimLineScore`, `DimPairScore`, `DimLineContext`, `DimLineCrowding`, `DimLineMeasurement`, `IDimLineMeasurer`, `MeanDepthProfile`, `DimensionReferenceDensity`, `OutlineObstacleSet`, `DimensionLineIds` |
| `Perimeter/`  | `Perimeter*`, `PlanOutline`                                                                                                                                                                                                                                                                                                |
| `Walls/`      | `PlanWallAxes`, `WallStubMerge`, `RoomHoleTargetCollector`                                                                                                                                                                                                                                                                 |
| `Rooms/`      | `RoomBoundary*`, `RoomIdHandOff`, `RoomLineCornerJoin`, `RoomLineDimensionIdCollector`, `RoomLineReach`, `RoomLineWallExtender`, `RoomOffsetLineBuilder*`, `RoomOutline`, `RoomIsoperimetricArea`                                                                                                                          |
| `Merging/`    | `RoomLineMerger`, `RoomMergePair`, `MergeAxisSearch`, `MergeScoreGate`, `RetainedMerge`, `FinalCollinearMerge`, `SharedFaceMerger`, `UnifiedDuplicateMerge`, `StayReason`                                                                                                                                                  |
| `Selection/`  | `Duplicate*`, `FaceDuplicate*`, `FaceKeepRules`, `Opposite*`, `SupportUsage`, `DimensionReferenceSelection`, `DimensionReferenceCounter`, `DimensionChainRequests`                                                                                                                                                         |
| `Planning/`   | `DimensionPlan`, `DimensionAnalysis`, `PlanEvaluation`, `PlanSearch`, `PlanVerification`, `PlanGridRemoval`, `PlanTextForecast`, `PlanAxisPositions`                                                                                                                                                                       |
| `Dimensions/` | `DimensionPlacement`, `PlanLineDimensioner`, `DimensionFacePick`, `DimensionFaceClip`, `FaceTable`, `LineDimensionWitness`                                                                                                                                                                                                 |
| `TextLayout/` | прежний `Services/TextLayout`, `DimensionText*`, `PairTextPacking`                                                                                                                                                                                                                                                         |
| `Copy/`       | все `DimensionCopy*`                                                                                                                                                                                                                                                                                                       |

Если файл по содержимому явно относится к другой папке из таблицы, он переносится туда.

## Один этап «04 Линии помещений»

- `DimStep.Finish` становится `DimStep.Rooms` (значение 4). `CornerJoin`, `Weight`, `Offset`, `RoomMerge` удаляются, их числа не переиспользуются.
- Порядок внутри этапа прежний: границы → углы → отсев по весу → сдвиг → склейка. Это обычные вызовы подряд, без `switch` по этапам и накопительных списков `ByStep`, `Finish`, `Result`; для сообщения `bounds: N` хватает счётчика.
- Вместе с ними удаляется мёртвый код: параметр `steps` у `CollectBoundaryLines`, фильтры по `Enabled` и ветка `!smallRoomEnabled` (эти шаги отключить нельзя, условие всегда истинно), `RoomSteps`, `IsRoomStep`.
- `StageGroup` удаляется целиком: шаги плана — список `[Extend, CrossMerge]`, кэш граней — обычный `if (PerimeterEnabled)`.
- `ReadDisabledSteps` принимает из XML только `Extend` и `CrossMerge` (как `SetOptionalStageEnabled`) вместо списка исключений, иначе старый файл настроек смог бы отключить отбор дублей.
- Один слой `04 DIM Rooms`: один снимок после склейки, только линии помещений. Периметр эти шаги не меняют, он уже на слое 02.
- Причина сдвига (`OffsetWhy`) добавляется в `FormatLineFacts`: сейчас она печатается только как разница двух снимков и с одним снимком пропала бы.
- Старые флаги отладки и видимости в XML: пять имён переназначаются на `Rooms` в `RemapStepName`. В `ReadFlagMap` значения объединяются по ИЛИ для любого этапа, без условия `SmallRoom || Creation`.
- Пороги этих этапов ссылаются на `Rooms`, по одному разу в каждом списке.

## Перенумерация

| Было                                    | Станет |
| --------------------------------------- | ------ |
| 09 Отбор дублей линий                   | 05     |
| 10 Дотягивание концов                   | 06     |
| 11 Склейка по всему плану               | 07     |
| 12 Отбор граней и склейка               | 08     |
| 13 Размещение линий                     | 09     |
| 14 Создание и текст                     | 10     |
| 15 Видимость размеров (строка настроек) | 11     |

Имя слоя записано в документах Revit:

- все имена, действующие до этого изменения (`04 DIM Finish` … `14 DIM Text` и `14 DIM Creation`), добавляются в `RenumberedLayers` со своим этапом, пять этапов помещения — с `Rooms`. Этот список и удаляет старые линии, и переносит видимость; `_former` только удаляет;
- `06 DIM Extend` и `07 DIM CrossMerge` убираются из `_former`, потому что снова становятся действующими;
- константа `DimLineStyles.Creation` и её ветка в `TryGetStep` удаляются, `14 DIM Creation` записывается строкой.

Номера не пишутся там, где без них можно: в комментариях — имя `DimStep`, в подсказках настроек — `GetStageNumber`, в `DescribeSettings` — тоже, `Order` строки видимости размеров вычисляется из последнего номера. Цифры остаются в `DimensionSettingsCatalog` и именах слоёв. Старые ссылки на «07» и «08» (сдвиг и склейка помещения) называются по шагу, иначе они укажут на новые этапы.

В том же коммите правятся `Docs/AutoDimension*.md`, `AutoDimensionModule/AGENTS.md`, ADR и `GLOSSARY.md`. `CHANGELOG` и `Docs/Research` не переписываются, в `CHANGELOG` добавляется запись.

## Общий код

Выносится только то, что значит одно и то же; похожие формулы с разным смыслом остаются. Где помощник уже есть, вызывается он.

| Что повторяется                                                | Где                                                   | Что сделать                                                                                         |
| -------------------------------------------------------------- | ----------------------------------------------------- | --------------------------------------------------------------------------------------------------- |
| Ось отрезка нужна многим классам, а живёт внутри сшивки углов  | `RoomLineCornerJoin`                                  | `AxisSpan` — отдельный тип в `Lines/` вместе с `CreateAxisSpan`, `GetPointAt`, `CreatePaddedBounds` |
| Перекрытие отрезков `Math.Min(…) - Math.Max(…)` (11 мест)      | отбор, склейка, копирование, `PlanarMath`             | `PlanarMath.Overlap` в `GeometryUtils`; результат со знаком, без обрезки в нуле                     |
| `FormatNumber` (3 копии), `FormatShift` (2)                    | `DimensionPlan`, `PlanEvaluation`, `PlanTextForecast` | один класс в `Planning/`                                                                            |
| Список идентификаторов `Ids` для журнала контура (2)           | `PerimeterContour`, `PerimeterElementFinder`          | один метод в `Perimeter/`                                                                           |
| Миллиметры в журнале копирования (`Mm` повторяет `FormatMm`)   | `DimensionCopyGeometry`                               | вызывать `DimensionCopyFaceMatcher.FormatMm`                                                        |
| Обнуление высоты точки вручную                                 | `RoomPointIndex`                                      | вызывать `PlanarMath.Flatten`                                                                       |
| Настройки границ помещения `SpatialElementBoundaryOptions` (2) | `RoomBoundaryCollector`                               | один метод там же                                                                                   |
| Слоты подписи на линии соседа (2 похожих блока)                | `LabelCandidates`                                     | вызывать `BuildSingleSideSlots`; в первом блоке дополнительно отфильтровать `emittedSteps`          |

Заметного сокращения кода это не даст — десятки строк. Если при переносе найдётся ещё копия, она объединяется по тому же правилу. Два `GetPointAt` для `ChainFact` считают в разных единицах и остаются.

## Что заметит пользователь

- Пропадает просмотр промежуточного результата шагов помещения отдельными слоями.
- Из журнала пропадают построчные изменения между этими шагами, в том числе список линий, отсеянных по весу.
- На слое 04 только линии помещений, без периметра (сегодня слой склейки показывает и его).
- Номера этапов в окне и новых журналах отличаются от прежних.
- Размеры строятся как раньше.

## Проверка

- `Debug.R19`, `Debug.R23`, `Debug.R26` с `-warnaserror`; все четыре тестовых проекта.
- Тесты этапов и слоёв обновляются; добавляется проверка переноса старых флагов XML, в том числе «один включён, следующий выключен».
- Прогон на реальной модели в Revit в эту работу не входит. Равенство размеров подтверждают тесты и неизменный порядок вызовов.

## Порядок работы

Три коммита: объединение этапов, перенос по папкам, вынос общего кода. Перенос — это `git mv`, namespace, `using`, пути `Compile Include` в тестовых проектах и namespace тестовых заглушек, без изменения логики. Так изменения логики видны отдельно от переименований.

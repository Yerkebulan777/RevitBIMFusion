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

| Папка         | Что в ней                                                                                                                                                                                                                                                                                                                                    |
| ------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Pipeline/`   | `PlanDimensionCoordinator`, `DimensionBatch`, `DimensionRunState`, `DimensionRunProfile`, `DimensionResult`, `RunCompletion`, `PlanViewRun`, `RunLines`, `PlanHostSnapshot`, `PlanXyIndex`, `TraceIds`, `DimensionCategoryVisibility`, `DimStyleToggle`, `ExistingDimensionRule`, `ExistingLinearDimensionPolicy`, `DimensionReferencePairs` |
| `Settings/`   | `DimensionAlgorithmSettings`, `DimensionSettingsCatalog`, `DimensionThresholds`, `DimensionVisibility`, `DimLineStyles`, `DimLineStyleNames`                                                                                                                                                                                                 |
| `Journal/`    | `DimLineJournal`, `DimLineLogText`, `DimLineSnapshots`                                                                                                                                                                                                                                                                                       |
| `Lines/`      | `DimensionModels`, `BoundaryWeight`, `BoundaryWeightResolver`, `DimLineScore`, `DimPairScore`, `DimLineContext`, `DimLineCrowding`, `DimLineMeasurement`, `IDimLineMeasurer`, `MeanDepthProfile`, `DimensionReferenceDensity`, `OutlineObstacleSet`, `DimensionLineIds`                                                                      |
| `Perimeter/`  | `Perimeter*`, `PlanOutline`                                                                                                                                                                                                                                                                                                                  |
| `Walls/`      | `PlanWallAxes`, `WallStubMerge`, `RoomHoleTargetCollector`                                                                                                                                                                                                                                                                                   |
| `Rooms/`      | `RoomBoundary*`, `RoomIdHandOff`, `RoomLineCornerJoin`, `RoomLineDimensionIdCollector`, `RoomLineReach`, `RoomLineWallExtender`, `RoomOffsetLineBuilder*`, `RoomOutline`, `RoomIsoperimetricArea`                                                                                                                                            |
| `Merging/`    | `RoomLineMerger`, `RoomMergePair`, `MergeAxisSearch`, `MergeScoreGate`, `RetainedMerge`, `FinalCollinearMerge`, `SharedFaceMerger`, `UnifiedDuplicateMerge`, `StayReason`                                                                                                                                                                    |
| `Selection/`  | `Duplicate*`, `FaceDuplicate*`, `FaceKeepRules`, `Opposite*`, `SupportUsage`, `DimensionReferenceSelection`, `DimensionReferenceCounter`, `DimensionChainRequests`                                                                                                                                                                           |
| `Planning/`   | `DimensionPlan`, `DimensionAnalysis`, `PlanEvaluation`, `PlanSearch`, `PlanVerification`, `PlanGridRemoval`, `PlanTextForecast`, `PlanAxisPositions`                                                                                                                                                                                         |
| `Dimensions/` | `DimensionPlacement`, `PlanLineDimensioner`, `DimensionFacePick`, `DimensionFaceClip`, `FaceTable`, `LineDimensionWitness`                                                                                                                                                                                                                   |
| `TextLayout/` | прежний `Services/TextLayout`, `DimensionText*`, `PairTextPacking`                                                                                                                                                                                                                                                                           |
| `Copy/`       | все `DimensionCopy*`                                                                                                                                                                                                                                                                                                                         |

Если файл по содержимому явно относится к другой папке из таблицы, он переносится туда.

## Один этап «04 Линии помещений»

- `DimStep.Finish` становится `DimStep.Rooms` (значение 4). `CornerJoin`, `Weight`, `Offset`, `RoomMerge` удаляются, их числа не переиспользуются.
- Порядок внутри этапа прежний: границы → углы → отсев по весу → сдвиг → склейка. Это обычные вызовы подряд, без `switch` по этапам и словаря промежуточных списков.
- `StageGroup.Room` удаляется: в ней остаётся только отбор дублей, он переходит в `Fixed`.
- Один слой `04 DIM Rooms` с итоговыми линиями. Сообщения журнала всех шагов пишутся в раздел этого этапа.
- Старые флаги отладки и видимости в XML: включён любой из пяти — включён новый этап.
- Пороги этих этапов ссылаются на `Rooms`.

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

Имя слоя записано в документах Revit. Все прежние имена должны удаляться при прогоне и переноситься по видимости. `06 DIM Extend` и `07 DIM CrossMerge` уже есть в списке старых имён (`_former`): оттуда их нужно убрать, потому что они снова становятся действующими.

Номера этапов обновляются в коде, подсказках настроек, `Docs/AutoDimension*.md`, ADR и `GLOSSARY.md`. `CHANGELOG` и `Docs/Research` не переписываются, в `CHANGELOG` добавляется запись.

## Общий код

Поиск одинаковых тел методов и повторяющихся блоков нашёл немного буквальных копий. Выносится только то, что значит одно и то же; похожие формулы с разным смыслом остаются.

| Что повторяется                                                              | Где                                                   | Куда                                   |
| ---------------------------------------------------------------------------- | ----------------------------------------------------- | -------------------------------------- |
| Точка на оси `GetPointAt`: живёт в сшивке углов, а нужна пяти другим классам | `RoomLineCornerJoin`                                  | вместе с `AxisSpan` в `Lines/`         |
| Перекрытие отрезков `Math.Min(…) - Math.Max(…)`                              | около 9 мест в отборе, склейке, копировании           | `PlanarMath.Overlap` в `GeometryUtils` |
| `FormatNumber` (3 копии), `FormatShift` (2)                                  | `DimensionPlan`, `PlanEvaluation`, `PlanTextForecast` | один класс в `Planning/`               |
| `Log` контура здания (2)                                                     | `PerimeterContour`, `PerimeterElementFinder`          | один метод в `Perimeter/`              |
| Настройки границ помещения `SpatialElementBoundaryOptions` (2)               | `RoomBoundaryCollector`                               | один метод там же                      |
| Слоты подписи на линии соседа (2 похожих блока)                              | `LabelCandidates`                                     | один метод там же                      |

Заметного сокращения кода это не даст — десятки строк. Если при переносе найдётся ещё копия, она объединяется по тому же правилу.

## Что заметит пользователь

- Пропадает просмотр промежуточного результата шагов 04–07 отдельными слоями.
- Номера этапов в окне и новых журналах отличаются от прежних.
- Размеры строятся как раньше.

## Проверка

- `Debug.R19`, `Debug.R23`, `Debug.R26` с `-warnaserror`; все четыре тестовых проекта.
- Тесты этапов и слоёв обновляются; добавляется проверка переноса старых флагов XML.
- Прогон на реальной модели в Revit в эту работу не входит. Равенство размеров подтверждают тесты и неизменный порядок вызовов.

## Порядок работы

Три коммита: объединение этапов, перенос по папкам (`git mv`, без изменения кода кроме namespace и `using`), вынос общего кода. Так изменения логики видны отдельно от переименований.

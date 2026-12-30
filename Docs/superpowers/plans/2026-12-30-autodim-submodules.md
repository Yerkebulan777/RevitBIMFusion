# AutoDIM: подмодули и один этап помещения — план реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** объединить этапы помещения в один, разложить модуль по темам и убрать дубли, не меняя построенные размеры.

**Architecture:** три независимых коммита: логика этапов и номера → перенос файлов без изменения логики → общие методы. Порядок вызовов внутри этапа помещения остаётся прежним.

**Tech Stack:** C# 14, Revit API 2019–2026, PolySharp, xUnit (net8.0).

**Spec:** [дизайн-документ](../specs/2026-12-30-autodim-submodules-design.md)

## Global Constraints

- Расчёты, пороги, построенные размеры и копирование на этажи не меняются; крупные файлы не разрезаются.
- Перед правкой символа — `impact` GitNexus, перед каждым коммитом — `node .gitnexus/run.cjs detect-changes --scope all --repo .` ([AGENTS.md](../../../AGENTS.md)). Переименования — инструментом `rename`, не заменой текста.
- Плоская геометрия — только в `GeometryUtils`.
- Документация правится в том же коммите; `CHANGELOG` и `Docs/Research` не переписываются.
- Коммиты и `push` — в `master`, без force. `push` один раз, после задачи 3.
- Все команды запускаются из корня репозитория. Сборка одной конфигурации (в плане «build R23»):
  `dotnet build RevitBIMFusion.sln -c Debug.R23 -warnaserror -p:LaunchRevit=false -p:DeployAddin=false -p:DeployRevitAddin=false`

## Review Focus

Что вероятнее всего сломает пользователю; у каждой строки есть проверка в задаче 1.

1. Старый XML с разными флагами у пяти этапов («один включён, следующий выключен»): новый этап остаётся включённым.
2. Документ со старыми линиями `04 DIM Finish` … `14 DIM Creation`: линии удаляются, видимость переносится.
3. Старый XML с `Enabled="false"` у этапа помещения или отбора дублей: ничего не отключается.
4. Отладка этапа 04: причина сдвига остаётся в журнале.
5. Окно настроек: в «Шаги» порога этап 04 не повторяется.

---

### Задача 1: Один этап «04 Линии помещений» и новые номера

**Files:**

- Modify: `AutoDimensionModule/Core/` — `DimensionSettingsCatalog.cs`, `DimensionAlgorithmSettings.cs`, `DimLineStyleNames.cs`, `DimLineStyles.cs`, `DimLineSnapshots.cs`, `PlanDimensionCoordinator.cs`, `DimensionThresholds.cs`
- Modify: `AutoDimensionModule/Services/` — `RoomBoundaryCollector.cs`, `RoomBoundaryPipeline.cs`, `RoomLineCornerJoin.cs`
- Modify: `AutoDimensionModule/Ui/DimensionSettingsRows.cs`
- Test: `AutoDimensionModule.Tests/` — `Planning/DimensionStageTableTests.cs`, `Planning/DimensionGroupExecutionTests.cs`, `Dimension/DimensionAlgorithmSettingsTests.cs`, `Dimension/DimensionStepRowTests.cs`, `Dimension/DimensionCategoryRowTests.cs`, `DimLine/DimLineSnapshotsTests.cs`, `WinnerHostStubs.cs`
- Docs: `Docs/AutoDimension*.md`, `Docs/adr/*.md`, `GLOSSARY.md`, `AutoDimensionModule/AGENTS.md`, `CHANGELOG.md`

**Interfaces (Produces):**

- `enum DimStep { Contour = 1, Perim = 2, Faces = 3, Rooms = 4, Extend = 8, SmallRoom = 9, CrossMerge = 10, Dimensions = 12, Planning = 18, Creation = 19 }`
- `StageInfo(DimStep Step, int Number, string Title, string LogTitle, string LayerName, StageSection Section, string Description, bool JournalOnly = false, bool Optional = false)`
- `DimensionSettingsCatalog.PlanSteps` = `[DimStep.Extend, DimStep.CrossMerge]`
- `DimLineStyles`: новая `Rooms = "04 DIM Rooms"`; у существующих констант меняются только значения: `SmallRoom = "05 DIM LineSelection"`, `Extend = "06 DIM Extend"`, `CrossMerge = "07 DIM CrossMerge"`, `References = "08 DIM References"`, `Planning = "09 DIM Placement"`, `Text = "10 DIM Text"`
- `RoomBoundaryCollector.CollectBoundaryLines(IEnumerable<Room> rooms, ViewPlan view, PlanHostSnapshot hosts, List<DimLine> perimeter, DimLineContext context) : RunLines`
- Удаляются: `StageGroup`, `DimStepState`, `DimensionAlgorithmSettings.Steps` и `GetStepsInGroup`, `RoomSteps`, `PreparationSteps`, `IsRoomStep`, `ApplyRoomStage`, `DimLineStyles.Creation`

- [ ] **Step 1: Написать тесты нового поведения**

В `DimensionStageTableTests` заменить строки `RenumberedLayerUsesItsCurrentStageVisibility`, добавив все прежние имена:

```csharp
[InlineData("04 DIM Finish", "04")]
[InlineData("05 DIM CornerJoin", "04")]
[InlineData("06 DIM Weight", "04")]
[InlineData("07 DIM Offset", "04")]
[InlineData("08 DIM RoomMerge", "04")]
[InlineData("09 DIM LineSelection", "05")]
[InlineData("10 DIM Extend", "06")]
[InlineData("11 DIM CrossMerge", "07")]
[InlineData("12 DIM References", "08")]
[InlineData("13 DIM Placement", "09")]
[InlineData("14 DIM Text", "10")]
[InlineData("14 DIM Creation", "10")]
// прежние восемь строк 09 DIM SmallRoom … 15 DIM Text остаются, номера: 05, 05, 06, 07, 08, 09, 10, 10
```

и два теста:

```csharp
[Fact]
public void CurrentLayerNamesAreNotListedAsFormer()
    => Assert.Empty(DimensionSettingsCatalog.Stages.Select(static stage => stage.LayerName)
        .Intersect(DimLineStyles.RenumberedLayers.Select(static layer => layer.Name)));

[Fact]
public void ThresholdStepsDoNotRepeat()
    => Assert.All(DimensionSettingsCatalog.Items, static info => Assert.Equal(info.Steps.Distinct(), info.Steps));
```

В `DimensionAlgorithmSettingsTests` вместо `LegacyXmlAddsCornerStageBeforeTheOtherRoomSteps`:

```csharp
[Fact]
public void LegacyRoomStageFlagsMergeIntoRooms()
{
    string path = Path.Combine(_temp.Create(), "legacy-rooms.xml");
    File.WriteAllText(path, """
        <AutoDimensionAlgorithm>
          <Steps><Step Name="SmallRoom" Enabled="false"/><Step Name="RoomMerge" Enabled="false"/></Steps>
          <Debug><Step Name="Offset" Value="true"/><Step Name="RoomMerge" Value="false"/></Debug>
          <Shown><Layer Name="Weight" Value="true"/><Layer Name="Finish" Value="false"/></Shown>
        </AutoDimensionAlgorithm>
        """);

    DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

    Assert.True(loaded.IsEnabled(DimStep.Rooms));
    Assert.True(loaded.IsEnabled(DimStep.SmallRoom));
    Assert.True(loaded.DebugEnabled[DimStep.Rooms]);
    Assert.True(loaded.Shown[DimStep.Rooms]);
    Assert.True(loaded.TrySave(path));
    string saved = File.ReadAllText(path);
    Assert.Contains("Name=\"Rooms\"", saved);
    Assert.DoesNotContain("Name=\"Offset\"", saved);
}
```

В `DimLineSnapshotsTests`:

```csharp
[Fact]
public void FirstSnapshotPrintsOffsetReason()
{
    var snapshots = new DimLineSnapshots();
    var traces = new TraceIds();
    snapshots.Capture("rooms", [Line(traces.Allocate()) with { OffsetWhy = "(base250+gap50)" }]);

    DimLineSnapshots.Batch batch = Assert.Single(snapshots.WritePendingSnapshots(traces).ToArray());

    Assert.Equal(" + Brickwork 1000 mm (base250+gap50)", Assert.Single(batch.Lines).Change);
}
```

- [ ] **Step 2: Обновить ожидания существующих тестов**

| Тест                                                     | Новое значение                                                                                                                             |
| -------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------ |
| `DisplayOrderHasSeparateCornerStage…`                    | имя `DisplayOrderIsContiguous`; `Contour, Perim, Faces, Rooms, SmallRoom, Extend, CrossMerge, Dimensions, Planning, Creation`; номера 1–10 |
| `StepKeysDoNotReuseRetiredValues`                        | `1, 2, 3, 4, 8, 9, 10, 12, 18, 19`                                                                                                         |
| `GroupsKeepDefaultOrder`                                 | только `PlanSteps`, `(int)DimStep.Faces == 3`, `(int)DimStep.Rooms == 4`, `JournalOnly`                                                    |
| `CornerThresholdsBelongOnlyToCornerStage`                | `Steps` = `Rooms`                                                                                                                          |
| `LayerNamesFollowTheCombinedStageNumbering`              | десять имён из Interfaces по порядку, начиная с `01 DIM Contour`                                                                           |
| `LogTitlesStayFrozen`                                    | `contour, perimeter, faces, room lines, line selection, end extend, cross merge, dimensions, placement, create dimensions`                 |
| номера в `Placement…`, `Dimensions…`, `Creation…`        | `09`, `08`, `10`; `Assert` про `StageGroup.Fixed` удалить                                                                                  |
| `SummaryListsUiNumbers…`                                 | `disabled 07; debug 08,10; visible 10. Stage 05 …`                                                                                         |
| `SummaryReportsBothOperationsOfMergedStage09`            | `Stage09` → `LineSelection` в имени, `"05"`                                                                                                |
| `DimensionStepRowTests` / `DimensionCategoryRowTests`    | `05, 08, 09, 10` / `11`                                                                                                                    |
| `DimensionGroupExecutionTests`                           | `Finish` → `Rooms`, строки про `CornerJoin` и `StageGroup.Preparation` удалить                                                             |
| тесты с `loaded.Steps` и `GetStepsInGroup`               | проверять `IsEnabled(…)`; `DefaultOrderExtendsEndsBeforeCrossMerge` удалить                                                                |
| `StartsWith("05 DIM CornerJoin ")` (два файла)           | `"04 DIM Rooms "`                                                                                                                          |
| `StayJournalTests`, `RetainedMergeCharacterizationTests` | `11/12/13 DIM` → `07/08/09 DIM`                                                                                                            |
| `WinnerHostStubs.IsDebugEnabled`                         | `DimStep.Rooms`                                                                                                                            |

- [ ] **Step 3: Убедиться, что тесты падают**

Run: `dotnet test AutoDimensionModule.Tests`
Expected: ошибка компиляции `DimStep` не содержит `Rooms`.

- [ ] **Step 4: Таблица этапов и имена слоёв**

- Строка каталога: `DimStep.Rooms, 4, "Линии помещений", "room lines", DimLineStyles.Rooms, StageSection.Rooms`, описание: «Строит линии помещений по чистовой отделке, сводит концы в углах, отсеивает короткие, сдвигает внутрь помещения и склеивает лежащие на одной оси.» Порядок `Stages` — порядок значений `DimStep`.
- Пороги: `Finish`, `CornerJoin`, `Weight`, `Offset`, `RoomMerge` → `Rooms`, без повторов в списке.
- `RenumberedLayers`: двенадцать имён из Step 1; `_former`: убрать `06 DIM Extend` и `07 DIM CrossMerge`, вместо константы `Creation` записать строку `"14 DIM Creation"`; ветку `style == Creation` в `TryGetStep` удалить.
- `GetColor`: пять веток помещения → `Rooms => new Color(0, 170, 170)`.
- `DimensionCategoryRow.Order` => `(DimensionSettingsCatalog.OrderedStages[^1].Number + 1).ToString("00")`.

- [ ] **Step 5: Настройки и XML**

`_executionOrder`, `Steps`, `DimStepState`, `GetStepsInGroup` удалить. `TrySave` и `ReadDisabledSteps` идут по `DimensionSettingsCatalog.PlanSteps`. Координатор: `if (state.Algorithm.PerimeterEnabled)` вместо цикла по `Preparation`; `MergeAcrossPlan` — цикл по `PlanSteps` с `settings.IsEnabled(step)`.

**Learn by Doing (пишет человек):** переназначение в `RemapStepName` пяти старых имён на `Rooms`. К нему в `ReadFlagMap` значения объединяются для любого этапа: `map[step] |= IsXmlFlagEnabled(element);`.

- [ ] **Step 6: Сборщик помещений и снимок**

- `CollectState`: удалить `Finish`, `ByStep`, `Result`.
- На каждое помещение подряд: `MergeFinishChords` → (счётчик `bounds`) → `StitchCorners` → `AttachIds` → `RoomBoundaryFilter.DropShort` → `RoomOffsetLineBuilder.ApplyOffset` → `RoomLineMerger.MergeInsideRoom` с `ContourCollinearPerpMm` дважды.
- Один снимок `DimLineJournal.CaptureSnapshot(DimLineStyles.Rooms, …)` без периметра; сообщение `rooms: N, bounds: M` туда же.
- Ветку `!smallRoomEnabled` удалить. Отбор дублей в `RoomBoundaryPipeline` и условие `IsEnabled(DimStep.SmallRoom)` не меняются.
- `RoomLineCornerJoin`: журнал и `IsDebugEnabled` — на `Rooms`.
- `DimLineSnapshots.FormatLineFacts`: после длины добавить `OffsetWhy`, если он не пуст.

- [ ] **Step 7: Номера в тексте**

- `DescribeSettings` и подсказки каталога берут `GetStageNumber(…)` или называют этап словами. `RoomOffsetBaseNote` — без номера: «На склейке по всему плану …» (это `const` выше `_byStep`, вызвать из него `GetStageNumber` нельзя).
- В комментариях номер заменить именем `DimStep`, подбирая этап **по смыслу фразы**: часть номеров уже устарела (`DimensionThresholds.cs` «Stage 13»).
- Проверка: `git grep -nE "(этап[а-я]*|[Ss]tage|[Нн]а) [01][0-9]\b" -- "AutoDimensionModule/*.cs"` — пусто, кроме совпадений с миллиметрами («на 10 мм»).

- [ ] **Step 8: Тесты и сборка**

Run: `dotnet test AutoDimensionModule.Tests` → все проходят. Run: build R23 → 0 предупреждений.

- [ ] **Step 9: Документация**

Таблица этапов в `Docs/AutoDimension.md` — десять строк; номера и `ApplyRoomStage` в остальных `Docs/AutoDimension*.md`, ADR 0001/0003/0004, `GLOSSARY.md`, `AutoDimensionModule/AGENTS.md`. В правиле «Новый этап» заменить «прежнее — в `_former`» на «прежнее — в `RenumberedLayers`». В `CHANGELOG.md`, `[Unreleased] → Changed`:

> **AutoDIM** builds room lines in one stage, `04 Линии помещений`, instead of five (04–08); the later stages are renumbered 05–10. Old stage layers are removed on the next run and their visibility carries over. The journal no longer shows line-by-line changes between the room steps, and layer 04 no longer repeats the perimeter. Dimensions are unchanged. [AutoDIM](Docs/AutoDimension.md#этапы).

- [ ] **Step 10: Commit**

`detect-changes`, затем `refactor(autodim): merge the room stages into one`.

---

### Задача 2: Подмодули по темам

**Files:**

- Move (`git mv`): всё из `AutoDimensionModule/Core`, `Models`, `Services`
- Modify: `AutoDimensionModule/Ui/*.cs`, `RevitBIMFusion/Commands/AutoDimension*.cs` (`using`), все тесты и заглушки, `AutoDimensionModule.Tests.csproj`
- Docs: `AutoDimensionModule/AGENTS.md`, `Docs/AutoDimension-TextLayout.md`

**Interfaces (Produces):** namespace `AutoDimensionModule.<Папка>` для каждой папки таблицы.

| Папка         | Файлы (`.cs`)                                                                                                                                                                                                                                                                                                  |
| ------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Pipeline/`   | `PlanDimensionCoordinator`, `DimensionBatch`, `DimensionRunState`, `DimensionRunProfile`, `DimensionResult`, `RunCompletion`, `PlanViewRun`, `PlanHostSnapshot`, `DimensionCategoryVisibility`, `DimStyleToggle`, `ExistingDimensionRule`, `ExistingLinearDimensionPolicy`, `DimensionReferencePairs`          |
| `Settings/`   | `DimensionAlgorithmSettings`, `DimensionSettingsCatalog`, `DimensionThresholds`, `DimensionVisibility`, `DimLineStyles`, `DimLineStyleNames`                                                                                                                                                                   |
| `Journal/`    | `DimLineJournal`, `DimLineLogText`, `DimLineSnapshots`                                                                                                                                                                                                                                                         |
| `Lines/`      | `DimensionModels`, `RunLines`, `PlanXyIndex`, `TraceIds`, `BoundaryWeight`, `BoundaryWeightResolver`, `DimLineScore`, `DimPairScore`, `DimLineContext`, `DimLineCrowding`, `DimLineMeasurement`, `IDimLineMeasurer`, `MeanDepthProfile`, `DimensionReferenceDensity`, `OutlineObstacleSet`, `DimensionLineIds` |
| `Perimeter/`  | `Perimeter*`, `PlanOutline`                                                                                                                                                                                                                                                                                    |
| `Walls/`      | `PlanWallAxes`, `WallStubMerge`, `RoomHoleTargetCollector`                                                                                                                                                                                                                                                     |
| `Rooms/`      | `RoomBoundary*`, `RoomIdHandOff`, `RoomLineCornerJoin`, `RoomLineDimensionIdCollector`, `RoomLineReach`, `RoomLineWallExtender`, `RoomOffsetLineBuilder*`, `RoomOutline`, `RoomIsoperimetricArea`                                                                                                              |
| `Merging/`    | `RoomLineMerger`, `RoomMergePair`, `MergeAxisSearch`, `MergeScoreGate`, `RetainedMerge`, `FinalCollinearMerge`, `SharedFaceMerger`, `UnifiedDuplicateMerge`, `StayReason`                                                                                                                                      |
| `Selection/`  | `Duplicate*`, `FaceDuplicate*`, `FaceKeepRules`, `Opposite*`, `SupportUsage`, `DimensionReferenceSelection`, `DimensionReferenceCounter`, `DimensionChainRequests`                                                                                                                                             |
| `Planning/`   | `DimensionPlan`, `DimensionAnalysis`, `PlanEvaluation`, `PlanSearch`, `PlanVerification`, `PlanGridRemoval`, `PlanTextForecast`, `PlanAxisPositions`                                                                                                                                                           |
| `Dimensions/` | `DimensionPlacement`, `PlanLineDimensioner`, `DimensionFacePick`, `DimensionFaceClip`, `FaceTable`, `LineDimensionWitness`                                                                                                                                                                                     |
| `TextLayout/` | всё из `Services/TextLayout`, `DimensionText*`, `PairTextPacking`                                                                                                                                                                                                                                              |
| `Copy/`       | все `DimensionCopy*`                                                                                                                                                                                                                                                                                           |

- [ ] **Step 1: Перенести файлы** по таблице через `git mv`. Run: `git ls-files AutoDimensionModule/Core AutoDimensionModule/Models AutoDimensionModule/Services` → пусто после добавления в индекс.
- [ ] **Step 2: Namespace и `using`.** Явные `using`, без `global using`. Заглушки `WinnerHostStubs.cs`, `SharedMergeHostStubs.cs` объявляют namespace настоящего типа (`DimLineJournal` — `Journal`, `DimensionReferenceCounter` — `Selection`). Пути `Compile Include` и `Link` в тестовом проекте повторяют новые.
- [ ] **Step 3: Проверка**

Run: build R23 → 0 предупреждений (лишний `using` — тоже ошибка). Run: `dotnet test AutoDimensionModule.Tests` → все проходят.
Run: `git grep -nE 'AutoDimensionModule[.\\/](Core|Services|Models)|Services/TextLayout' -- '*.cs' '*.csproj' '*.xaml' 'AutoDimensionModule/AGENTS.md' 'Docs/AutoDimension*.md'` → пусто.
Run: `git diff --cached -M --stat` → только переименования с малой долей изменённых строк.

- [ ] **Step 4: Commit** — `detect-changes`, затем `refactor(autodim): group the module into topic folders`.

---

### Задача 3: Общий код

**Files:**

- Create: `AutoDimensionModule/Lines/AxisSpan.cs`, `AutoDimensionModule/Planning/PlanFormat.cs`
- Modify: `GeometryUtils/PlanarMath.cs`, файлы из списка ниже, `AutoDimensionModule.Tests.csproj`
- Test: `OtherModules.Tests/PlanarMathTests.cs`

**Interfaces (Produces):**

- `public static double PlanarMath.Overlap(double firstMin, double firstMax, double secondMin, double secondMax)` — со знаком, отрицательное значение означает зазор
- `internal readonly record struct AxisSpan(XYZ Direction, XYZ ShiftNormal, double AlongMin, double AlongMax, double PerpOffset)` с `Length`, `Reversed`, `static AxisSpan Create(XYZ start, XYZ end, XYZ direction, XYZ shiftNormal)`, `XYZ GetPointAt(double along, double cutZ = 0)`, `XyBox CreatePaddedBounds(double pad)`
- `internal static class PlanFormat { static string Number(double value); static string Shift(double value); }` — форматы `"0.#"` и `"+0.#;-0.#;0"`, `InvariantCulture`

- [ ] **Step 1: Тест перекрытия**

```csharp
[Theory]
[InlineData(0, 10, 5, 20, 5)]
[InlineData(0, 10, 10, 20, 0)]
[InlineData(0, 10, 15, 20, -5)]
[InlineData(0, 10, 2, 3, 1)]
public void OverlapIsSignedCommonLength(double aMin, double aMax, double bMin, double bMax, double expected)
    => Assert.Equal(expected, PlanarMath.Overlap(aMin, aMax, bMin, bMax));
```

Run: `dotnet test OtherModules.Tests` → ошибка компиляции, `Overlap` нет.

- [ ] **Step 2: `Overlap` и замены.** Места: `git grep -nE "Math\.Min\([^;]*\)\s*-\s*Math\.Max\(" -- AutoDimensionModule GeometryUtils` (12, включая `SegmentsHaveAlongOverlap`). После замены эта команда находит только сам `Overlap`.
- [ ] **Step 3: `AxisSpan`** переносится из `RoomLineCornerJoin` целиком; вызовы — `AxisSpan.Create`, `span.GetPointAt`, `span.CreatePaddedBounds`. Новый файл добавить в `Compile Include`.
- [ ] **Step 4: Мелкие копии**

| Что                                                                                   | Как                                                                                                                                              |
| ------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------ |
| `FormatNumber`, `FormatShift` в `DimensionPlan`, `PlanEvaluation`, `PlanTextForecast` | `PlanFormat.Number` / `.Shift`; метод с тем же именем в `DimensionTextLayoutSession` не трогать                                                  |
| локальные `Ids` в `PerimeterContour`, `PerimeterElementFinder`                        | один `internal static string FormatIds(IEnumerable<long> ids)` в `PerimeterContour`; `Distinct` и сортировка сохраняются                         |
| `Mm` в `DimensionCopyGeometry`                                                        | вызывать `DimensionCopyFaceMatcher.FormatMm` для каждого значения                                                                                |
| ручное обнуление Z в `RoomPointIndex`                                                 | `PlanarMath.Flatten`                                                                                                                             |
| `SpatialElementBoundaryOptions` в `RoomBoundaryCollector` (2)                         | `private static SpatialElementBoundaryOptions CreateBoundaryOptions()`, вызывающий код по-прежнему делает `using`                                |
| слоты линии соседа в `LabelCandidates` (2)                                            | `BuildSingleSideSlots(new(1, LabelLayoutConfig.NeighborFitAlongSteps), sign, isNeighborLine: true)`; в первом блоке отфильтровать `emittedSteps` |

- [ ] **Step 5: Полная проверка**

Run: `npm test` → все четыре проекта проходят.
Run: build для `Debug.R19`, `Debug.R23`, `Debug.R26` → 0 предупреждений.
`impact`/`detect-changes` не показывают символов вне задуманного.

- [ ] **Step 6: Commit и push** — `refactor(autodim): share the duplicated helpers`, затем `git push origin master`.

## Что не проверяется

Прогон на модели в Revit в план не входит: `RoomBoundaryCollector`, удаление старых слоёв и перенос видимости тестами не покрыты. Равенство размеров опирается на неизменный порядок вызовов.

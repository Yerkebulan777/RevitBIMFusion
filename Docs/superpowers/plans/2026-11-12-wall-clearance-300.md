# Единый минимум 300 мм до оси параллельной стены при склейке — План реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Установить на этапах 08, 09 и 12 единый минимум `300` мм до оси параллельной стены при сдвиге (независимо от стороны стены) и убрать блокировку запасного сдвига полосой `(300; 500)` мм.

**Architecture:** Объединяем два порога (`MergeWallAxisMinMm = 500` и `MergeWallAxisHardMinMm = 300`) в один `DimensionThresholds.MergeWallAxisMinMm = 300.0`, добавляем миграционную версию `WallAxisVersion` в `DimensionAlgorithmSettings` для сброса старого `500` из пользовательских XML, удаляем `IsGapInShiftBand` в `RoomMergePair` и лишний параметр `hardMinMm` в `PlanWallAxes.FindBlockingParallelWall`, а также обновляем документацию и тесты.

**Tech Stack:** C# 14 / .NET 8 (тесты `AutoDimensionModule.Tests` на xUnit), MSBuild `Debug.R23` (`net48` + PolySharp).

**Spec:** [docs/superpowers/specs/2026-11-12-wall-clearance-300-design.md](../specs/2026-11-12-wall-clearance-300-design.md)

## Global Constraints

- Этапы 08, 09 и 12 используют единый стеновой шлюз (`RoomMergePair`, `PlanWallAxes`): минимум до оси параллельной стены при сдвиге — `300` мм (`MergeWallAxisMinMm`), независимо от стороны стены.
- Сохраняется защита линий, уже стоявших со своей стороны ближе `300` мм (`min(priorMm, 300)`), при условии отсутствия перехода через ось стены.
- Правила `CollinearSameLineMm` (50 мм), `OwnWallMaxMm` (1500 мм) и оценка `WallBetween` не меняются.
- В каталоге настроек (`DimensionSettingsCatalog.Items`) должно быть ровно одно описание на каждое свойство `DimensionThresholds` (`CatalogCoversEveryThresholdPropertyOnce`).
- Документация [Docs/AutoDimension-Merging.md](../../Docs/AutoDimension-Merging.md) обновляется синхронно с кодом.

## Review Focus

1. **Старый `AutoDimensionAlgorithm.xml` с сохранённым `MergeWallAxisMinMm=500`:** без сброса по `WallAxisVersion` на рабочей машине пользователя останется `500` вместо `300` — покрывается тестом в `DimensionAlgorithmSettingsTests`.
2. **Точная граница `300` мм vs `299` мм при переходе через ось стены:** `300` мм разрешено, `299` мм отклоняется (`near-wall ... 299<300`) — покрывается тестом на `Mid` и при сдвиге от стены.
3. **Зазор `150` мм с той же стороны стены vs перешагивание стены:** прежний зазор `150` мм разрешён на `150`/`200` мм, но при переходе на другую сторону стены требуется полный порог `300` мм — проверяется в `PlanWallAxes` / `MergeAxisWallTests`.
4. **Другая параллельная стена после запасного сдвига на `300` мм:** стена в `299` мм от новой оси блокирует сдвиг, стена в `300` мм пропускается — обновляется и проверяется в `MergeInsideRoomTests` и `MergeAxisWallTests`.
5. **Пара по разные стороны стены с зазорами `50` мм и `400` мм (`7021586+7021643`):** при встречных нормалях `Mid` (`175 < 300`) и `Parent` (`50 < 300`) отклоняются, а запасной сдвиг от стены ставит пару в `300` мм от оси стены — добавляется отдельный тест в `MergeAxisStepRuleTests`.

---

### Task 1: Единый порог `MergeWallAxisMinMm = 300.0` и миграция старых XML настроек

**Files:**

- Modify: `AutoDimensionModule/Core/DimensionThresholds.cs:149-152`
- Modify: `AutoDimensionModule/Core/DimensionSettingsCatalog.cs:237-240`
- Modify: `AutoDimensionModule/Core/DimensionAlgorithmSettings.cs:21-25,169-180,270-272`
- Test: `AutoDimensionModule.Tests/DimensionAlgorithmSettingsTests.cs`

**Interfaces:**

- Produces: `DimensionThresholds.MergeWallAxisMinMm` (default `300.0`), без `MergeWallAxisHardMinMm`; `DimensionAlgorithmSettings` с атрибутом `WallAxisVersion = "1"`.

- [ ] **Step 1: Написать падающий тест в `AutoDimensionModule.Tests/DimensionAlgorithmSettingsTests.cs`**

Проверить, что загрузка старого XML без `WallAxisVersion="1"` с `<Threshold Name="MergeWallAxisMinMm" Value="500"/>` и удалённым `MergeWallAxisHardMinMm` сбрасывает `MergeWallAxisMinMm` в `300`, а при наличии `WallAxisVersion="1"` пользовательское значение (например, `350`) сохраняется.

```csharp
[Fact]
public void LoadResetsLegacyMergeWallAxisMinMmWithoutWallAxisVersion()
{
    string legacyPath = Path.Combine(_temp.Create(), "legacy-wall-axis.xml");
    File.WriteAllText(legacyPath, """
        <AutoDimensionAlgorithm ScoreVersion="1" MergeThresholdVersion="1">
          <Threshold Name="MergeWallAxisMinMm" Value="500" />
          <Threshold Name="MergeWallAxisHardMinMm" Value="300" />
        </AutoDimensionAlgorithm>
        """);

    DimensionAlgorithmSettings legacy = DimensionAlgorithmSettings.Load(legacyPath);
    Assert.Equal(300.0, legacy.Values[nameof(DimensionThresholds.MergeWallAxisMinMm)]);

    legacy.Values[nameof(DimensionThresholds.MergeWallAxisMinMm)] = 350.0;
    string currentPath = Path.Combine(_temp.Create(), "current-wall-axis.xml");
    Assert.True(legacy.TrySave(currentPath));
    DimensionAlgorithmSettings current = DimensionAlgorithmSettings.Load(currentPath);
    Assert.Equal(350.0, current.Values[nameof(DimensionThresholds.MergeWallAxisMinMm)]);
}
```

- [ ] **Step 2: Запустить тест и убедиться, что он падает**

Run: `dotnet test AutoDimensionModule.Tests --filter LoadResetsLegacyMergeWallAxisMinMmWithoutWallAxisVersion --nologo`
Expected: FAIL (`Expected: 300, Actual: 500`).

- [ ] **Step 3: Обновить порог, каталог и версию XML**

1. В `AutoDimensionModule/Core/DimensionThresholds.cs:150-151`:
   - изменить значение `MergeWallAxisMinMm` на `300.0`;
   - удалить `MergeWallAxisHardMinMm`.
2. В `AutoDimensionModule/Core/DimensionSettingsCatalog.cs:238-239`:
   - удалить строку `MergeWallAxisHardMinMm`;
   - обновить описание `MergeWallAxisMinMm` (единый минимальный отступ 300 мм при сдвиге к стене и при переходе через ось стены, с сохранением меньшего положительного прежнего зазора со своей стороны; коллинеарные ≤ 50 мм не проверяются).
3. В `AutoDimensionModule/Core/DimensionAlgorithmSettings.cs`:
   - добавить `private const string WallAxisVersion = "1";`;
   - в `Load` пропускать `name == nameof(DimensionThresholds.MergeWallAxisMinMm)` при `(string?)root.Attribute(nameof(WallAxisVersion)) != WallAxisVersion`;
   - в `TrySave` добавлять `new XAttribute(nameof(WallAxisVersion), WallAxisVersion)` на `root`.

- [ ] **Step 4: Запустить тесты настроек и каталога**

Run: `dotnet test AutoDimensionModule.Tests --filter "FullyQualifiedName~DimensionAlgorithmSettingsTests|FullyQualifiedName~Catalog" --nologo`
Expected: PASS (включая `CatalogCoversEveryThresholdPropertyOnce` и `LoadResetsLegacyMergeWallAxisMinMmWithoutWallAxisVersion`).

---

### Task 2: Унификация стенового шлюза (`PlanWallAxes` и `RoomMergePair`) под 300 мм

**Files:**

- Modify: `AutoDimensionModule/Services/PlanWallAxes.cs:62-110`
- Modify: `AutoDimensionModule/Services/RoomMergePair.cs:157-229,305-308,333-366`
- Test: `AutoDimensionModule.Tests/MergeInsideRoomTests.cs`
- Test: `AutoDimensionModule.Tests/MergeAxisWallTests.cs`
- Test: `AutoDimensionModule.Tests/MergeAxisStepRuleTests.cs`

**Interfaces:**

- Consumes: `DimensionThresholds.MergeWallAxisMinMm` (300.0).
- Produces: `PlanWallAxes.FindBlockingParallelWall(AxisSpan axis, AxisSpan frame, AxisSpan item, IReadOnlyList<Axis> walls, double limitMm)` без `hardMinMm`; `RoomMergePair.TryShiftAwayFromWall` без `IsGapInShiftBand`.

- [ ] **Step 1: Обновить существующие тесты и добавить новые тесты под новое правило 300 мм**

1. В `AutoDimensionModule.Tests/MergeInsideRoomTests.cs`:
   - переименовать `BandLineFacingWallBlocksShift` → `BandLineFacingWallAllowsShift`, проверить `Assert.True(shifted.HasValue)` и `300d`;
   - переименовать `NearWallShiftNeedsFiveHundredFromFacingParallelWall` → `NearWallShiftNeedsThreeHundredFromFacingParallelWall` с `InlineData(1, 2)`, `InlineData(599, 2)`, `InlineData(600, 1)` (от сдвинутой оси `300` стена на `1` и `599` даёт `299 < 300` → отказ, а на `600` даёт `300 >= 300` → успех).
2. В `AutoDimensionModule.Tests/MergeAxisWallTests.cs`:
   - в `ShiftAfterThreeWallFailuresIsRechecked`: проверить `[InlineData(0, 1)]`, `[InlineData(600, 1)]` (300 мм от 300), `[InlineData(599, 2)]` (299 мм от 300).
   - добавить тест `CloserPriorSameSideGapStillRequiresFullLimitOnWallCrossing`: линия на `150` мм с одной стороны и перешагивающая на `-299` мм отклоняется (`299<300`), а на `-300` мм или `+150` мм принимается.
3. В `AutoDimensionModule.Tests/MergeAxisStepRuleTests.cs`:
   - в `WallRejectedMidpointAndParentFallBackWithoutStep5`: обновить вторую проверку (`Line(3)` на `400` и `Line(4)` на `-100` теперь склеиваются с отступом `300` от стены `y=0`, так как `Mid=150<300` отпадает, а `Parent=400` при переходе `-100 -> 400` имеет зазор `400>=300`? Стоп: `400 >= 300`, поэтому при едином `300` мм `Parent = 400` пройдёт сразу! Значит для теста, проверяющего именно запасной сдвиг от стены при полосе `300–500` мм, взять пару как в реальном логе `7021586+7021643`: `Line(3)` на `-50` (`bestParent` с `denseFaces`) и `Line(4)` на `400` со встречной нормалью — здесь `Mid = 175 < 300` и `Parent = -50` (`50 < 300`) оба отклоняются стеной `y = 0`, и срабатывает сдвиг на `±300` от стены `y = 0`!).

- [ ] **Step 2: Запустить обновлённые тесты и убедиться, что они падают на старом коде**

Run: `dotnet test AutoDimensionModule.Tests --filter "BandLineFacingWallAllowsShift|NearWallShiftNeedsThreeHundredFromFacingParallelWall|ShiftAfterThreeWallFailuresIsRechecked|CloserPriorSameSideGapStillRequiresFullLimitOnWallCrossing|WallRejectedMidpointAndParentFallBackWithoutStep5" --nologo`
Expected: FAIL.

- [ ] **Step 3: Обновить `PlanWallAxes.cs` и `RoomMergePair.cs`**

1. В `AutoDimensionModule/Services/PlanWallAxes.cs:62-110`:
   - убрать параметр `hardMinMm` (и `hardBound`, `reachBound`);
   - использовать `limitBound` напрямую; если `boundMm == 0 && OverlapsAnyLine(frame, item, wallMin, wallMax)`, присваивать `boundMm = limitBound`.
2. В `AutoDimensionModule/Services/RoomMergePair.cs`:
   - удалить `IsGapInShiftBand`;
   - в `TryShiftAwayFromWall`:
     - заменить `MergeWallAxisHardMinMm` на `MergeWallAxisMinMm` (порог `block.Gap >= MergeWallAxisMinMm` и сдвиг `wallPerp + side * UnitManager.MmToFoot(DimensionThresholds.MergeWallAxisMinMm)`);
     - убрать `(frameFaces && IsGapInShiftBand(frameMm)) || (itemFaces && IsGapInShiftBand(itemMm))` из условия выхода на строке 177, оставив `if (!(frameNear || itemNear)) return (null, null);`;
   - в `FindNearbyWallBlock`: передавать `DimensionThresholds.MergeWallAxisMinMm` в `PlanWallAxes.FindBlockingParallelWall`.

- [ ] **Step 4: Запустить все тесты `AutoDimensionModule.Tests`**

Run: `dotnet test AutoDimensionModule.Tests --nologo`
Expected: PASS (все тесты пройдены).

---

### Task 3: Документация и финальная проверка сборки

**Files:**

- Modify: `Docs/AutoDimension-Merging.md:45-68`

- [ ] **Step 1: Обновить `Docs/AutoDimension-Merging.md`**

Обновить разделы «Границы прижима» и «Когда разрешён сдвиг до 300 мм» (строки 47–68):

- зафиксировать единый минимум `300` мм (`MergeWallAxisMinMm`) до оси параллельной стены при сдвиге к стене и при переходе через её ось, с сохранением прежнего меньшего зазора со своей стороны;
- убрать упоминание `MergeWallAxisHardMinMm = 300` как отдельного «пола» поверх `500` мм и запрета полосы `(300; 500)` мм;
- уточнить пример под `300` мм.

- [ ] **Step 2: Проверить решение тестами и сборкой `Debug.R23` с `-warnaserror`**

Run: `dotnet test AutoDimensionModule.Tests --nologo && dotnet build -c "Debug.R23" -p:DeployAddin=false --nologo -warnaserror`
Expected: 0 failed, 0 skipped, 0 warnings, 0 errors.

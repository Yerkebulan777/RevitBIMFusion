# AutoDimensionModule

> Алгоритм — [`AutoDimension.md`](../Docs/AutoDimension.md), [`AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md), [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md), [`AutoDimension-TextLayout.md`](../Docs/AutoDimension-TextLayout.md). Геометрия: [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md). Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md).

Лента: раскрывающаяся **AUTODIM** (иконка и вид как у EXPORT): **Run** — весь прогон (диалог H/V, размеры, снимки `01 DIM Contour`…`13 DIM Extra` и `15 DIM Text`); слои **01–13**, **14 Dims**, **Lines Rooms**; **Settings** — `DimensionSettingsWindow` ([настройки](../Docs/AutoDimension.md#настройки-алгоритма-settings)). Снимки прогона сначала скрыты, размеры остаются на виде. Видимость кнопок — [`AutoDimension.md`](../Docs/AutoDimension.md#видимость-кнопок): **01–13** включают и выключают свой слой и при показе открывают категорию «Линии»; **14 Dims** показывает «Размеры» и контур `15 DIM Text` вместе, пока скрыт хотя бы один, и скрывает оба, когда видны оба; **Lines Rooms** скрывает на виде категорию «Линии» и не меняет слои **01–13** и `15 DIM Text`; «Помещения» переключает по видимости категории и ставит тот же флаг всем подкатегориям. Правка ленты, `DimStyleToggle` или `DimLineJournal.HideStage` сохраняет этот абзац. Прошлые снимки снимаются, включая старый `13 DIM Cull` и прежние `08 DIM Nested`…`12 DIM Extra`. Лог `Logs/DIM/{RevitFileName} DIM.log`: у каждой линии создание, изменение, поза оси (`H n=+Y along/perp`, оба знака оси схлопываются в `H`/`V`) и ElementId DetailLine. Старые `11 DIM Place/Proxy/Reject/Obstacle/Leader` снимаются.

| Зона | Точки входа |
|------|-------------|
| Оркестрация | `PlanDimensionCoordinator` (CutZ и диалог H/V на каждом прогоне) |
| Периметр | `PerimeterElementFinder` → `PerimeterFacadePack` → `PerimeterContour` → offset / outer face |
| Помещения | `RoomBoundaryPipeline`: finish → gap → room merge → offset → cross merge → drop short → nested 6.1 → extend → holes 6.2 → filter 6.3 / 6.4 → Id (порядок по умолчанию; `04`…`13` выключаются и переставляются в группе — `DimensionAlgorithmSettings`). Победителя пары в 6.2 / 6.3 / 6.4 выбирает `DimLineScore`. Манипуляции `DimLine` — таблица в [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md#жизненный-цикл-dimline); правка этого конвейера обновляет таблицу в той же правке |
| Размеры | `DimensionPlacement` + `PlanLineDimensioner.TryCreate` |
| Текст | `TextLayout/` (Classifier → Candidates → BatchLayout → Apply), `DimensionTextLayoutSession` |
| Политика | `ExistingLinearDimensionPolicy` (locked/Grid оставить) |
| Настройки | `DimensionSettingsCatalog` (параметры по шагам) → `DimensionAlgorithmSettings` (XML, `Apply` в начале прогона) → `Ui/DimensionSettingsWindow` |

IFC finish: `Nice3point.Revit.Api.RevitAPIIFC`. Новый параметр — через `PlanDimensionCoordinator.Execute`. Новый порог — свойство `DimensionThresholds` + строка `DimensionSettingsCatalog.Items` (тест `CatalogCoversEveryThresholdPropertyOnce`). Производное от порога — вычисляемое свойство, не `static readonly`: иначе значение из Settings не применится.

# AutoDimensionModule

> Алгоритм — [`AutoDimension.md`](../Docs/AutoDimension.md), [`AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md), [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md), [`AutoDimension-TextLayout.md`](../Docs/AutoDimension-TextLayout.md). Геометрия: [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md). Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md).

Лента: раскрывающаяся **AUTODIM** (иконка и вид как у EXPORT): **Run** — весь прогон (диалог H/V, размеры, снимки `01 DIM Contour`…`08 DIM Weight`, `10 DIM Extend`, `11 DIM Opposite` и `15 DIM Text`); **Settings** — `DimensionSettingsWindow` ([настройки](../Docs/AutoDimension.md#настройки-алгоритма-settings)): шаги `04`–`08`, `10`–`11`, у CrossMerge на панели оба набора порогов. Снимки прогона `01`…`11` сначала скрыты, размеры и зелёный контур эталона `15 DIM Text` остаются на виде. Видимость слоёв, «Размеры», «Эталон» и «Помещения» — флажки Settings ([видимость](../Docs/AutoDimension.md#видимость-слоёв)). Правка ленты, `DimStyleToggle` или `DimLineJournal.HideStage` сохраняет этот абзац. Прошлые снимки снимаются, включая старые `11 DIM Holes`, `12 DIM Opposite`, `12 DIM Shared`, `13 DIM Cull`, `13 DIM Extra`, прежние `08 DIM Nested`…`12 DIM Extra` и бывший `09 DIM Nested`. Лог `Logs/DIM/{RevitFileName} DIM.log`: у каждой линии создание, изменение, поза оси (`H n=+Y along/perp`, оба знака оси схлопываются в `H`/`V`) и ElementId DetailLine. Старые `11 DIM Place/Proxy/Reject/Obstacle/Leader` снимаются.

| Зона | Точки входа |
|------|-------------|
| Оркестрация | `PlanDimensionCoordinator` (CutZ и диалог H/V на каждом прогоне; повтор из Settings — сохранённые типы без диалога) |
| Периметр | `PerimeterElementFinder` → `PerimeterFacadePack` → `PerimeterContour` → offset / outer face |
| Помещения | `RoomBoundaryPipeline`: 03 Finish → 04 Gap → 05 Merge → 06 Offset → 07 Cross → 08 Weight → 10 Extend → 11 Opposite → Id (порядок по умолчанию; в группе переставляются `04`–`05` и `06`–`08`, `10`–`11` — `DimensionAlgorithmSettings`). На 08 периметр без сегментов имеет вес `Insulation` и проходит тот же `DropShort`. На 10 дотягиваются и линии периметра. На 07 склейка разрывов и поглощение вложенной той же стороны. Общее помещение и одинаковый вес — поперечный порог склейки ×3. На 11 встречные, которые продолжают прямую и ближе 150 мм поперёк, склеиваются в одну линию посередине; победителя остальных пар выбирает `DimLineScore`. Манипуляции `DimLine` — таблица в [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md#жизненный-цикл-dimline); правка этого конвейера обновляет таблицу в той же правке |
| Размеры | `DimensionPlacement` + `PlanLineDimensioner.TryCreate` |
| Текст | `TextLayout/` (Classifier → Candidates → BatchLayout → Apply), `DimensionTextLayoutSession` |
| Политика | `ExistingLinearDimensionPolicy` (locked/Grid оставить) |
| Настройки | `DimensionSettingsCatalog` (параметры по шагам) → `DimensionAlgorithmSettings` (XML, `Apply` в начале прогона) → `Ui/DimensionSettingsWindow` |

IFC finish: `Nice3point.Revit.Api.RevitAPIIFC`. Новый параметр — через `PlanDimensionCoordinator.Execute`. Новый порог — свойство `DimensionThresholds` + строка `DimensionSettingsCatalog.Items` (тест `CatalogCoversEveryThresholdPropertyOnce`). Производное от порога — вычисляемое свойство, не `static readonly`: иначе значение из Settings не применится.

# AutoDimensionModule — Руководство по AI-агенту

> Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Алгоритм — только в Docs, не дублировать здесь: [`AutoDimension.md`](../Docs/AutoDimension.md) (оркестрация, TX, Revit API, TryCreate), [`AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md), [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md), [`AutoDimension-TextLayout.md`](../Docs/AutoDimension-TextLayout.md).

Лента **AutoDIM 1–5** (`AutoDimensionStop`); не Worker. 1–4 — синие `DetailLine` (`11 DIM Stage`); 5 — размеры, диалог H/V, в Debug ещё AABB (`11 DIM Proxy`). Прошлые `11 DIM *` снимаются. Лог: `Logs/DIM/{RevitFileName} DIM.log`.

## Структура

| Путь | Назначение |
|------|------|
| `Core/PlanDimensionCoordinator.cs` | `Execute`: CutZ всегда; диалог H/V только Full; Policy → hosts; 1–4 stage / 5 Full |
| `Core/DimensionThresholds.cs` | мм-пороги периметра и помещений; эталон текста — `LabelLayoutConfig` |
| `Core/AutoDimensionStop.cs` / `DimensionResult.cs` / `DimensionRunProfile.cs` | стоп ленты, итог команды, тайминг стадий |
| `Models/PlanDimensionSettings.cs` | `CutZ`, типы H/V на прогон; `Clear` в `finally` |
| `Models/DimensionModels.cs` / `RoomIsoperimetricArea.cs` | `RoomLine` / вес / `RoomRef`; iso-площадь |
| `Ui/PlanDimensionDialog.xaml(.cs)` | выбор линейных типов H/V |
| `Services/PlanDimensionTypePreferences.cs` | XML последних имён типов |
| `Services/RoomBoundaryPipeline.cs` | 02 finish → 03 offset/дотяг → 06 merge → Full: hole + фильтр + Id |
| `Services/PerimeterElementFinder.cs` | flood + фасадный пакет + сырые оси стен/колонн |
| `Services/PerimeterFacadePack.cs` | BFS до 5 слоёв стен после flood |
| `Services/PerimeterContour.cs` | boxing → guide → merge → углы → наружная грань → Outline-Id |
| `Services/PerimeterContourOffset.cs` | наружный offset `PerimeterOffsetMm` |
| `Services/PerimeterEdgeOuterFace.cs` | сдвиг на наружную грань до сбора Id |
| `Services/PlanXyIndex.cs` | AABB-сетка; ложные Visit — предикат у вызывающего |
| `Services/DimensionLineOverhang.cs` | вынос концов 150 мм |
| `Services/DimensionFacePick.cs` / `DimensionFaceClip.cs` | схлопывание граней; UV-попадание |
| `Services/DimensionPlacement.cs` | порядок цепочек + TryCreate + Remember |
| `Services/DimensionTextOutline.cs` / `DimensionTextGlyphs.cs` | номинальная рамка текста по типу |
| `Services/TextLayout/` | `LabelClassifier` → `LabelCandidates` → `LabelBatchLayout` → `LabelApply` |
| `Services/DimensionLineIds.cs` | Id комнат: Bound ∪ стыки Г ∪ Outline |
| `Services/PlanOutline.cs` | нативный Outline, Z = Cut Plane ± 5 фут |
| `Services/PlanHostSnapshot.cs` / `LineDimensionWitness.cs` | видимые стены/колонны; `IncludesHost` |
| `Services/ExistingLinearDimensionPolicy.cs` | locked/Grid оставить, остальные Delete |
| `Services/DimensionTextPositions.cs` | чтение `TextPosition` / сегментов |
| `Services/DimensionTextLayoutSession.cs` | Remember → Snapshot → Solve → Apply |
| `Services/PlanLineDimensioner.cs` | `TryCreate`: грани стен, `NewDimension` |
| `Services/RoomBoundaryCollector.cs` | IFC finish, вес, пробник, локальный merge |
| `Services/RoomBoundaryElementProbe.cs` / `RoomBoundaryPlanProbe.cs` | пробник 150×150 мм на Cut Plane |
| `Services/RoomBoundaryFilter.cs` | 5.2–5.5 после hole-пар |
| `Services/RoomLineDimensionIdCollector.cs` | Attach Id + density для placement |
| `Services/BoundaryWeightResolver.cs` | вес внешнего контура |
| `Services/RoomLineCornerJoin.cs` | осевой span `RoomLine` |
| `Services/RoomFinishGapCloser.cs` | коллинеарный дотяг на 02 |
| `Services/RoomLineMerger.cs` | merge в комнате (02) и общий (06) |
| `Services/RoomHolePairResolver.cs` / `RoomHoleGridReach.cs` / `RoomHoleTargetCollector.cs` | hole-пары и дотяг Grid/стен |
| `Services/RoomOffsetLineBuilder.cs` | finish-линии и inward-offset |
| `Services/RoomLineWallExtender.cs` | дотяг концов до оси стены |
| `Services/AxisTarget.cs` | осевая цель дотяга |

Планарная геометрия (`VectorHelper`, контур периметра) — [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md).

## Зависимости

- `Nice3point.Revit.Api.RevitAPIIFC` — `ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray`

## Добавление параметра

Расширить `PlanDimensionCoordinator.Execute` → передать через finder / сервисы помещений.

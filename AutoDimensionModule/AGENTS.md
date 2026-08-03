# AutoDimensionModule — AI Agent Guide

> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md).

Ribbon: поиск и выделение наружного периметра на активном Floor Plan. Размерные цепочки пока не строятся.

## Structure

| Path | Role |
|------|------|
| `Core/PlanDimensionCoordinator.cs` | Сбор вида (`ViewHelper.CollectVisibleElements`, шаг 0) → поиск периметра → выделение |
| `Core/DimensionThresholds.cs` | Пороги поиска периметра |
| `Services/PerimeterElementFinder.cs` | Flood-primary + topology fallback |
| `Services/PerimeterFindResult.cs` | Найденные элементы, `GridFloodFill`, topology |
| `GeometryUtils/*` | 2D topology для подтверждения периметра (см. [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md)) |

## Entry

- Ribbon `AutoDimensionCommand` → active view only; **not in Worker**
- Log: `Logs/DIM/{DocumentName} DIM.log`

## Дальнейшая работа

Размерные цепочки, привязки и изменение Room Bounding будут добавлены отдельным этапом после стабилизации поиска периметра.

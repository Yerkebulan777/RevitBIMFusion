# AutoDimensionModule — AI Agent Guide



> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md).



Ribbon: exterior perimeter selection + debug lines for perimeter and rooms on active Floor Plan.



## Structure



| Path | Role |

|------|------|

| `Core/PlanDimensionCoordinator.cs` | Pipeline: сбор вида (`ViewHelper.CollectVisibleElements`, шаг 0) → периметр → room-границы → отладочные линии |

| `Core/DimensionThresholds.cs` | Пороги мм (flood, merge, offset, contour) |

| `Services/PerimeterElementFinder.cs` | Flood-only поиск периметра + однократная подготовка осевых участков найденных стен |

| `Services/PerimeterFindResult.cs` | Elements + осевые участки контура (стены + колонны после merge) + исходные оси колонн |

| `Services/PerimeterDimensionService.cs` | Поочерёдная отрисовка: валидные стороны (чёрный) + висящие оси (красный, 1c) |

| `Services/PerimeterContourBuilder.cs` | GeometryUtils → Revit `Line`: валидный контур + оси висящих |

| `Services/RoomBoundaryCollector.cs` | Rooms + IFC finish + merge (2a–2b orchestration) |

| `Services/RoomBoundaryPostFilter.cs` | Пост-фильтры после merge (short / hiddenThin / sharedSmall) |

| `Services/RoomBoundingFilter.cs` | Room Bounding by wall width / утеплитель (1.5, Commit) |

| `Services/WallInsulationHelper.cs` | Insulation (теплоизоляция / воздушный зазор) + окно 50–150 |

| `Services/RoomLineMerger.cs` | Finish merge per room (2b) |

| `Services/RoomOffsetLineBuilder.cs` | Inward offset chains (2c) |

| `Services/RoomDimensionService.cs` | Room debug lines (2d) |

| `Models/DimensionModels.cs` | Room records |

| `GeometryUtils/*` | 2D topology (см. [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md)) |



Дефекты и backlog: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md).



## Dependencies



- `Nice3point.Revit.Api.RevitAPIIFC` — `ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray`



## Entry



- Ribbon `AutoDimensionCommand` → active view only; **not in Worker**

- Log: `Logs/DIM/{DocumentName} DIM.log`



## Add Parameter



Extend `PlanDimensionCoordinator.Execute` → pass through finder / room services.


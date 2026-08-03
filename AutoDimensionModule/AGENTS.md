# AutoDimensionModule — AI Agent Guide



> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md).



Ribbon: exterior perimeter selection + dimension chains + room dimensions (or debug lines) on active Floor Plan.



## Structure



| Path | Role |

|------|------|

| `Core/PlanDimensionCoordinator.cs` | Pipeline: сбор вида (`ViewHelper.CollectVisibleElements`, шаг 0) → периметр → room-границы. Флаги (`PerimeterDimensionsEnabled`, `RoomDimensionsEnabled`, `DebugLinesEnabled`) — приватные константы вверху класса |

| `Core/PlanDimensionThresholds.cs` | Пороги мм (flood, merge, offset, contour) |

| `Services/PerimeterElementFinder.cs` | Flood-primary + topology fallback/debug |

| `Services/PerimeterFindResult.cs` | Elements + `GridFloodFill` + `TopologyBuildResult` |

| `Services/WallCollinearClusterer.cs` | Collinear clusters (1b) |

| `Services/PerimeterDimensionService.cs` | Production dims / debug contour (1c) |

| `Services/PerimeterContourBuilder.cs` | Debug-контур из topology |

| `Services/DimensionChainWriter.cs` | Shared `NewDimension` loop |

| `Services/RoomBoundaryCollector.cs` | Rooms + IFC finish + merge (2a–2b orchestration) |

| `Services/RoomBoundaryPostFilter.cs` | Пост-фильтры после merge (short / hiddenThin / sharedSmall) |

| `Services/RoomBoundingFilter.cs` | Room Bounding by wall width / утеплитель (1.5, Commit) |

| `Services/WallInsulationHelper.cs` | Insulation (теплоизоляция / воздушный зазор) + окно 50–150 |

| `Services/RoomLineMerger.cs` | Finish merge per room (2b) |

| `Services/RoomOffsetLineBuilder.cs` | Inward offset chains (2c) |

| `Services/RoomDimensionService.cs` | Room dims / debug (2d) |

| `Models/DimensionModels.cs` | Chain/perimeter/room records |

| `GeometryUtils/*` | 2D topology (см. [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md)) |



Дефекты и backlog: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md).



## Dependencies



- `Nice3point.Revit.Api.RevitAPIIFC` — `ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray`



## Entry



- Ribbon `AutoDimensionCommand` → active view only; **not in Worker**

- Log: `Logs/DIM/{DocumentName} DIM.log`



## Add Parameter



Extend `PlanDimensionCoordinator.Execute` → pass through finder / room services.


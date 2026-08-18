using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger logger)
{
    private static readonly BuiltInCategory[] _collectCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
        BuiltInCategory.OST_RoomSeparationLines,
    ];

    public DimensionResult Execute(ViewPlan view)
    {
        Document doc = view.Document;
        var log = new DimLog(logger);

        log.Info("=== AutoDimension: view {ViewId} ({Level}) ===", view.Id, view.GenLevel?.Name);

        GeometryHelper.ClearRoomPolygonCache();

        IList<Element> collected = ViewHelper.CollectVisibleElements(doc, view, _collectCategories);

        PerimeterFindResult perimeterFindResult = PerimeterElementFinder.FindPerimeterElements(collected);

        if (perimeterFindResult.SelectedCount == 0)
        {
            return DimensionResult.Failure("Наружные элементы периметра не найдены.");
        }

        RoomCollectResult stages = CollectRoomBoundaries(view, collected, log);
        List<RoomLine> lines = RoomLineWallExtender.Extend(stages.Culled, view, log);

        int perimeterDrawn = 0;
        int roomDrawn = 0;

        if (TransactionHelper.CreateTransaction(doc, "Auto Dimension debug lines", () =>
            {
                // До отрисовки: иначе линии прошлого запуска остаются под новыми (backlog P2).
                _ = PlanDebugLineHelper.RemovePreviousDebugLines(
                    doc, view, log.Logger, [.. DebugWorksets.StyleNames, .. DebugWorksets.PreviousStyleNames]);
                PlanDebugLineHelper.TryDeleteNonBuiltInLineStyles(doc, log.Logger);
                var styles = DebugWorksets.Ensure(doc);

                perimeterDrawn = PerimeterDimensionService.DrawDebugLines(view, perimeterFindResult, styles.Perimeter);

                roomDrawn = RoomDimensionService.DrawStageLines(view, stages, lines, styles, log);
            },
            log.Logger))
        {
            log.Info(
                "== Итог: периметр {Perimeter}, комнаты {Room} ==",
                perimeterDrawn,
                roomDrawn);
        }

        GeometryHelper.LogRoomSideNormalSummary(log.Logger);

        return DimensionResult.Success();
    }

    // Стадия 5 — снимок офсетнутых линий без межкомнатного merge/дотяга (это только шаг 3,
    // внутри помещения). Стадия 6 — hole-пары + shared/вложенные. Стадии 2-4 — в
    // RoomBoundaryCollector.CollectBoundaryLines; стадия 7 — RoomLineWallExtender.Extend в Execute.
    private static RoomCollectResult CollectRoomBoundaries(ViewPlan view, IList<Element> collected, DimLog log)
    {
        RoomBoundingFilter.Apply(collected, log);
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        RoomEarlyStages early = RoomBoundaryCollector.CollectBoundaryLines(rooms, view, log);

        var crossMerged = new List<RoomLine>(early.Offset.Count);
        foreach (RoomLine line in early.Offset)
        {
            // 03/04 — полные снимки merge и offset; чисто Invisible не должны попасть в шаг 5.
            if (line.Weight == BoundaryWeight.Invisible)
            {
                log.InvisibleDropped();
                continue;
            }

            crossMerged.Add(line);
        }

        log.Flush(early.Finish.Count, early.LocalMerged.Count);

        List<RoomLine> holeResolved = RoomHolePairResolver.Apply(crossMerged, view, log);
        List<RoomLine> culled = RoomBoundaryFilter.Apply(holeResolved, log);

        return new RoomCollectResult(early.Finish, early.LocalMerged, early.Offset, crossMerged, culled);
    }
}

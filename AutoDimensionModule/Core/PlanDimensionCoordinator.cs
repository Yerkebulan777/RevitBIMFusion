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
            return DimensionResult.Failure("No exterior perimeter elements found.");
        }

        (RoomCollectResult stages, List<RoomLine> lines) = CollectRooms(view, collected, log);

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
                "== Result: perimeter {Perimeter}, rooms {Room} ==",
                perimeterDrawn,
                roomDrawn);
        }

        GeometryHelper.LogRoomSideNormalSummary(log.Logger);

        return DimensionResult.Success();
    }

    // Группа: Commit RB (авто-regen помещений) → сбор IFC в памяти → RollBack группы.
    // Явный Document.Regenerate не нужен. Отрисовка — отдельная TX.
    private static (RoomCollectResult Stages, List<RoomLine> Lines) CollectRooms(
        ViewPlan view, IList<Element> collected, DimLog log)
    {
        Document doc = view.Document;
        using TransactionGroup group = new(doc, "Temp room bounding");
        bool grouped = group.Start() == TransactionStatus.Started;
        if (!grouped)
        {
            log.Warn("RB transaction group failed to start; collecting with current Room Bounding");
        }

        try
        {
            if (grouped)
            {
                _ = TransactionHelper.CreateTransaction(
                    doc, "Temp room bounding", () => RoomBoundingFilter.Apply(collected, view, log), log.Logger);
            }

            RoomCollectResult stages = CollectRoomBoundaries(view, log);
            List<RoomLine> lines = RoomLineWallExtender.Extend(stages.Culled, view, log);
            return (stages, lines);
        }
        finally
        {
            if (grouped && !group.HasEnded())
            {
                _ = group.RollBack();
            }
        }
    }

    // Стадия 3 — локальный merge (только коллинеарная склейка). Стадия 5 — отсев чисто Invisible. Стадия 6 — общий merge всех линий.
    // Стадия 7 — hole-пары + shared/вложенные. Стадии 2-4 — в CollectBoundaryLines;
    // стадия 8 — RoomLineWallExtender.Extend в CollectRooms (после Commit RB, до отката группы).
    private static RoomCollectResult CollectRoomBoundaries(ViewPlan view, DimLog log)
    {
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        RoomEarlyStages early = RoomBoundaryCollector.CollectBoundaryLines(rooms, view, log);

        var afterInvisible = new List<RoomLine>(early.Offset.Count);
        foreach (RoomLine line in early.Offset)
        {
            // 03/04 — полные снимки merge и offset; чисто Invisible не должны попасть в шаг 5.
            if (line.Weight == BoundaryWeight.Invisible)
            {
                log.InvisibleDropped();
                continue;
            }

            afterInvisible.Add(line);
        }

        log.Flush(early.Finish.Count, early.LocalMerged.Count);

        List<RoomLine> crossMerged = RoomLineMerger.MergeLines(afterInvisible, log);
        List<RoomLine> holeResolved = RoomHolePairResolver.Apply(crossMerged, view, log);
        List<RoomLine> culled = RoomBoundaryFilter.Apply(holeResolved, log);

        return new RoomCollectResult(
            early.Finish, early.LocalMerged, early.Offset, afterInvisible, crossMerged, culled);
    }
}

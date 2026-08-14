using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Text;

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

        logger.LogInformation("=== AutoDimension: view {ViewId} ({Level}) ===", view.Id, view.GenLevel?.Name);

        GeometryHelper.ClearRoomPolygonCache();

        IList<Element> collected = ViewHelper.CollectVisibleElements(doc, view, _collectCategories);
        LogWallsNotCollected(doc, view, collected);

        PerimeterFindResult perimeterFindResult = PerimeterElementFinder.FindPerimeterElements(collected);

        if (perimeterFindResult.SelectedCount == 0)
        {
            return DimensionResult.Failure("Наружные элементы периметра не найдены.");
        }

        RoomCollectResult stages = CollectRoomBoundaries(doc, view, collected);
        List<RoomLine> lines = RoomLineWallExtender.Extend(stages.Culled, view, logger);

        int perimeterDrawn = 0;
        int roomDrawn = 0;

        if (TransactionHelper.CreateTransaction(doc, "Auto Dimension debug lines", () =>
            {
                // До отрисовки: иначе линии прошлого запуска остаются под новыми (backlog P2).
                _ = PlanDebugLineHelper.RemovePreviousDebugLines(
                    doc, view, logger, [.. DebugWorksets.StyleNames, .. DebugWorksets.PreviousStyleNames]);
                PlanDebugLineHelper.TryDeleteNonBuiltInLineStyles(doc, logger);
                var styles = DebugWorksets.Ensure(doc);

                perimeterDrawn = PerimeterDimensionService.DrawDebugLines(view, perimeterFindResult, styles.Perimeter);

                roomDrawn = RoomDimensionService.DrawStageLines(doc, view, stages, lines, styles, logger);
            },
            logger))
        {
            logger.LogInformation(
                "== Итог: периметр {Perimeter}, комнаты {Room} ==",
                perimeterDrawn,
                roomDrawn);
        }

        GeometryHelper.LogRoomSideNormalSummary(logger);

        return DimensionResult.Success();
    }

    // Стадии 5 (общий merge между комнатами, после Offset) → 6 (hole-пары + shared/вложенные,
    // объединённые BeforeCull+AfterCull). Стадии 2-4 — в RoomBoundaryCollector.CollectBoundaryLines;
    // стадия 7 (дотяг + отсев по длине/весу) — отдельно, RoomLineWallExtender.Extend в Execute.
    private RoomCollectResult CollectRoomBoundaries(Document doc, ViewPlan view, IList<Element> collected)
    {
        RoomBoundingFilter.Apply(collected, doc, logger);
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        RoomEarlyStages early = RoomBoundaryCollector.CollectBoundaryLines(rooms, view, collected, logger);

        int cornerHits = early.CornerHits;
        int cornerStubs = early.CornerStubs;
        List<RoomLine> crossMerged = RoomLineMerger.MergeLines(early.Offset, ref cornerHits, ref cornerStubs, logger);

        if (cornerHits > 0 || cornerStubs > 0)
        {
            logger.LogDebug(
                "room-corners: {Hits} ends extended, {Stubs} stubs dropped",
                cornerHits,
                cornerStubs);
        }

        List<RoomLine> holeResolved = RoomHolePairResolver.Apply(crossMerged, view, logger);
        List<RoomLine> culled = RoomBoundaryFilter.Apply(holeResolved, logger);

        return new RoomCollectResult(early.Finish, early.LocalMerged, early.Offset, crossMerged, culled);
    }

    private void LogWallsNotCollected(Document doc, ViewPlan view, IList<Element> collected)
    {
        if (view.GenLevel is null)
        {
            return;
        }

        var collectedIds = new HashSet<ElementId>(collected.Select(static element => element.Id));

        var missing = new StringBuilder();
        int count = 0;

        foreach (Element element in new FilteredElementCollector(doc)
            .OfClass(typeof(Wall))
            .WherePasses(new ElementLevelFilter(view.GenLevel.Id)))
        {
            if (collectedIds.Contains(element.Id))
            {
                continue;
            }

            RoomLineLog.AppendId(missing, element.Id);
            count++;
        }

        RoomLineLog.LogIds(logger, "вид: не собрано стен уровня", count, missing);
    }
}

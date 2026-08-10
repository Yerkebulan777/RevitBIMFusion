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

        logger.LogInformation("=== AutoDimension: {View} ({Level}) ===", view.Name, view.GenLevel?.Name);

        GeometryHelper.ClearRoomPolygonCache();

        IList<Element> collected = ViewHelper.CollectVisibleElements(doc, view, _collectCategories);

        PerimeterFindResult perimeterFindResult = PerimeterElementFinder.FindPerimeterElements(collected, logger);

        List<Element> perimeter = perimeterFindResult.Elements;

        if (perimeter.Count == 0)
        {
            return DimensionResult.Failure("Наружные элементы периметра не найдены.");
        }

        List<RoomLine> chains = CollectRoomBoundaries(doc, view, collected);

        int perimeterDrawn = 0;
        int roomDrawn = 0;

        if (TransactionHelper.CreateTransaction(doc, "Auto Dimension debug lines", () =>
            {
                // До отрисовки: иначе линии прошлого запуска остаются под новыми (backlog P2).
                PlanDebugLineHelper.RemovePreviousDebugLines(doc, view, logger);

                perimeterDrawn = PerimeterDimensionService.DrawDebugLines(view, perimeterFindResult, logger);

                roomDrawn = RoomDimensionService.DrawDebugLines(doc, view, chains, logger);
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

    private List<RoomLine> CollectRoomBoundaries(Document doc, ViewPlan view, IList<Element> collected)
    {
        RoomBoundingFilter.Apply(collected, doc, logger);
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        List<RoomLine> lines = RoomBoundaryCollector.Collect(rooms, view, logger);

        // Дотягивание концов — здесь, а не внутри Collect: оси стен берутся из собранных на виде
        // элементов, а отсев (9.3/9.4) обязан судить фактическую длину грани, до продления.
        return RoomLineWallExtender.Extend(lines, collected, logger);
    }



}

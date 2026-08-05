using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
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
        BuiltInCategory.OST_StructuralFraming,
        BuiltInCategory.OST_RoomSeparationLines,
    ];

    public DimensionResult Execute(ViewPlan view)
    {
        Document doc = view.Document;

        logger.LogInformation("=== Auto Dimension: {View}, level={Level} ===", view.Name, view.GenLevel?.Name);

        GeometryHelper.ClearRoomPolygonCache();

        IList<Element> collected = ViewHelper.CollectVisibleElements(doc, view, _collectCategories);
        LogCollectedElements(collected);

        PerimeterFindResult perimeterFindResult = PerimeterElementFinder.FindPerimeterElements(collected, logger);

        List<Element> perimeter = perimeterFindResult.Elements;

        if (perimeter.Count == 0)
        {
            return DimensionResult.Failure("Наружные элементы периметра не найдены.");
        }

        (List<RoomBoundarySegment> boundaries, IReadOnlyList<Wall> roomBoundingOffWalls) =
            CollectRoomBoundaries(doc, view, collected);

        int perimeterDrawn = 0;
        int roomDrawn = 0;
        int roomBoundingOffDrawn = 0;

        if (TransactionHelper.CreateTransaction(doc, "Auto Dimension debug lines", () =>
            {
                perimeterDrawn = PerimeterDimensionService.DrawDebugLines(view, perimeterFindResult, logger);
                roomBoundingOffDrawn = RoomDimensionService.DrawRoomBoundingOffAxes(
                    doc,
                    view,
                    roomBoundingOffWalls,
                    logger);
                List<RoomLine> chains = RoomOffsetLineBuilder.Build(boundaries, logger);
                roomDrawn = RoomDimensionService.DrawDebugLines(doc, view, chains, logger);
            },
            logger))
        {
            logger.LogInformation(
                "=== Auto Dimension debug: периметр={Perimeter}, комнаты={Room}, RoomBoundingOff={Off} ===",
                perimeterDrawn,
                roomDrawn,
                roomBoundingOffDrawn);
        }

        logger.LogDebug(
            "Выделение периметра: id={Ids}",
            string.Join(", ", perimeter.Select(e => e.Id.ToString())));

        new UIDocument(doc).Selection.SetElementIds([.. perimeter.Select(e => e.Id)]);

        GeometryHelper.LogRoomSideNormalSummary(logger);

        return DimensionResult.Success();
    }

    private (List<RoomBoundarySegment> Boundaries, IReadOnlyList<Wall> RoomBoundingOffWalls) CollectRoomBoundaries(
        Document doc,
        ViewPlan view,
        IList<Element> collected)
    {
        IReadOnlyList<Wall> roomBoundingOffWalls = RoomBoundingFilter.Apply(collected, doc, logger);

        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        List<RoomBoundarySegment> boundaries = RoomBoundaryCollector.Collect(rooms, view, logger);

        return (boundaries, roomBoundingOffWalls);
    }

    private void LogCollectedElements(IList<Element> collected)
    {
        int walls = 0;
        int columns = 0;
        int curves = 0;

        foreach (Element element in collected)
        {
            switch (element)
            {
                case Wall:
                    walls++;
                    break;

                case FamilyInstance { SuperComponent: null, Location: LocationPoint }:
                    columns++;
                    break;

                case Element { Location: LocationCurve }:
                    curves++;
                    break;
            }
        }

        logger.LogInformation(
            "Шаг 0: собрано элементов={Total} (стены={Walls}, колонны={Columns}, кривые={Curves})",
            collected.Count,
            walls,
            columns,
            curves);

        logger.LogDebug(
            "Шаг 0: id стен={WallIds}",
            string.Join(", ", collected.OfType<Wall>().Select(wall => wall.Id.ToString())));
    }
}

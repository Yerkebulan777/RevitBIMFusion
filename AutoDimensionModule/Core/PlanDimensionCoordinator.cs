using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger logger )
{
    private static readonly BuiltInCategory[] _collectCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
        BuiltInCategory.OST_StructuralFraming,
        BuiltInCategory.OST_RoomSeparationLines,
    ];

    private static readonly bool _perimeterDimensionsEnabled = false;
    private static readonly bool _roomDimensionsEnabled = false;
    private static readonly bool _debugLinesEnabled = true;

    public DimensionResult Execute(ViewPlan view)
    {
        Document doc = view.Document;

        logger.LogInformation("=== Auto Dimension: {View}, level={Level} ===", view.Name, view.GenLevel?.Name);

        GeometryHelper.ClearRoomPolygonCache();

        IList<Element> collected = ViewHelper.CollectVisibleElements(doc, view, _collectCategories);

        PerimeterFindResult perimeterFindResult = PerimeterElementFinder.FindPerimeterElements(collected, logger);

        List<Element> perimeter = perimeterFindResult.Elements;

        logger.LogInformation("Шаг 1: периметр={Count}", perimeter.Count);

        if (perimeter.Count == 0)
        {
            return DimensionResult.Failure("Наружные элементы периметра не найдены.");
        }

        List<RoomBoundarySegment> boundaries = _roomDimensionsEnabled
            ? CollectRoomBoundaries(doc, view, collected)
            : [];

        int perimeterCreated = -1;
        int roomCreated = -1;

        if (TransactionHelper.CreateTransaction(
            doc,
            (_perimeterDimensionsEnabled, _roomDimensionsEnabled, _debugLinesEnabled) switch
            {
                (true, true, true) => "Debug perimeter + room lines",
                (true, true, false) => "Perimeter + room dimensions",
                (true, false, true) => "Debug perimeter lines",
                (true, false, false) => "Perimeter dimensions",
                (false, _, true) => "Debug room lines",
                _ => "Room dimensions",
            },
            () =>
            {
                if (_perimeterDimensionsEnabled)
                {
                    perimeterCreated = CreatePerimeterDimensions(doc, view, perimeterFindResult, collected);
                }

                if (_roomDimensionsEnabled)
                {
                    roomCreated = CreateRoomDimensions(doc, view, boundaries);
                }
            },
            logger))
        {
            logger.LogInformation(
                "=== Auto Dimension итог: периметр={Perimeter}, комнаты={Room} ===",
                perimeterCreated >= 0 ? perimeterCreated.ToString() : "выкл",
                roomCreated >= 0 ? roomCreated.ToString() : "выкл");
        }

        new UIDocument(doc).Selection.SetElementIds([.. perimeter.Select(e => e.Id)]);
        logger.LogInformation("Выделено периметра: {Count}", perimeter.Count);

        GeometryHelper.LogRoomSideNormalSummary(logger);

        return DimensionResult.Success();
    }

    // --- Периметр ---

    private int CreatePerimeterDimensions(Document doc, ViewPlan view, PerimeterFindResult perimeterFindResult, IList<Element> collected)
    {
        if (_debugLinesEnabled)
        {
            _ = PerimeterDimensionService.DrawDebugLines(view, perimeterFindResult, collected, logger);
            return -1;
        }

        DimensionChainWriteResult result = PerimeterDimensionService.CreateChains(
            doc,
            view,
            perimeterFindResult.Elements,
            collected,
            perimeterFindResult.Grid,
            logger);

        if (result.Created == 0 && perimeterFindResult.Elements.Count > 0)
        {
            logger.LogWarning("Периметр: 0 цепочек из {PerimeterCount} элементов", perimeterFindResult.Elements.Count);
        }

        return result.Created;
    }

    // --- Внутренние линии (грани помещений) ---

    private List<RoomBoundarySegment> CollectRoomBoundaries(Document doc, ViewPlan view, IList<Element> collected)
    {
        _ = RoomBoundingFilter.Apply(collected, doc, logger);

        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        logger.LogInformation("Шаг 2a: помещений={Count}", rooms.Count);

        if (rooms.Count == 0)
        {
            logger.LogWarning("Помещения на уровне не найдены — room-размеры пропущены");
        }

        return RoomBoundaryCollector.Collect(rooms, view, logger);
    }

    private int CreateRoomDimensions(Document doc, ViewPlan view, List<RoomBoundarySegment> boundaries)
    {
        List<RoomLine> chains = RoomOffsetLineBuilder.Build(boundaries, logger);

        if (_debugLinesEnabled)
        {
            _ = RoomDimensionService.DrawDebugLines(doc, view, chains, logger);
            return -1;
        }

        if (chains.Count == 0 && boundaries.Count > 0)
        {
            logger.LogWarning("Offset: 0 цепочек из {BoundaryCount} merge-сегментов", boundaries.Count);
        }

        DimensionChainWriteResult result = RoomDimensionService.CreateChains(doc, view, chains, logger);
        return result.Created;
    }
}

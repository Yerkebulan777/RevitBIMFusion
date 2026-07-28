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
    public DimensionResult Execute(ViewPlan view)
    {
        Document doc = view.Document;
        IList<Element> collected = PlanViewElementCollector.CollectAndPrepare(doc, view, logger);
        List<Element> perimeter = PerimeterElementFinder.FindPerimeterElements(collected, logger);

        if (perimeter.Count == 0)
        {
            return DimensionResult.Failure("Наружные элементы периметра не найдены.");
        }

        var rooms = GetRoomsInView(view, doc).ToList();
        logger.LogInformation("Найдено помещений на этаже: {Count}", rooms.Count);

        List<RoomBoundarySegment> boundaries = RoomBoundaryCollector.Collect(rooms, logger);
        List<RoomOffsetLineCandidate> candidates = RoomOffsetLineBuilder.Build(boundaries, logger);
        List<RoomMergedOffsetLine> merged = RoomOffsetLineMerger.Merge(candidates, logger);

        _ = TransactionHelper.CreateTransaction(doc, "Room dimensions", () =>
        {
            int created = RoomDimensionService.CreateChains(doc, view, merged, logger);
            logger.LogInformation("Создано размерных цепочек в помещениях: {Count}", created);
        }, logger);

        new UIDocument(doc).Selection.SetElementIds([.. perimeter.Select(e => e.Id)]);
        logger.LogInformation("Выделено наружных элементов: {Count}", perimeter.Count);

        return DimensionResult.Success();
    }


    private static IEnumerable<Room> GetRoomsInView(ViewPlan view, Document doc)
    {
        FilteredElementCollector collector = new FilteredElementCollector(doc, view.Id)
            .OfClass(typeof(SpatialElement)).WherePasses(new RoomFilter());

        foreach (SpatialElement spatialElement in collector.Cast<SpatialElement>())
        {
            if (spatialElement is Room { Location: LocationPoint, Area: > 0 } room)
            {
                yield return room;
            }
        }
    }


}

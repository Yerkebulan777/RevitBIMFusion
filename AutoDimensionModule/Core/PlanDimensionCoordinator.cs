using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using AutoDimensionModule.Services;
using Microsoft.Extensions.Logging;

namespace AutoDimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger logger)
{
    public DimensionResult Execute(ViewPlan view)
    {
        Document doc = view.Document;
        FilteredElementCollector collected = PlanViewElementCollector.CollectAndPrepare(doc, view, logger);
        List<Element> perimeter = PerimeterElementFinder.FindPerimeterElements(collected, logger);

        if (perimeter.Count == 0)
        {
            const string message = "Наружные элементы периметра не найдены.";
            logger.LogWarning(message);
            return DimensionResult.Failure(message);
        }

        logger.LogInformation("Найдено помещений на этаже: {Count}", GetRoomsInView(view, doc).Count());

        new UIDocument(doc).Selection.SetElementIds([.. perimeter.Select(e => e.Id)]);
        logger.LogInformation("Выделено наружных элементов: {Count}", perimeter.Count);
        return DimensionResult.Success();
    }


    private static IEnumerable<Room> GetRoomsInView(ViewPlan view, Document doc)
    {
        var collector = new FilteredElementCollector(doc, view.Id);
        collector = collector.OfClass(typeof(Room)).WherePasses(new RoomFilter());

        foreach (Room room in collector.Cast<Room>())
        {
            if (room.Location is LocationPoint)
            {
                if (room.Area > 0)
                {
                    yield return room;
                }
            }
        }
    }


}

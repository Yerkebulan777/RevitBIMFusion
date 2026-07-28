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
        logger.LogInformation("Помещения: {Count}", rooms.Count);

        if (rooms.Count == 0)
        {
            logger.LogWarning("Помещения на виде не найдены — размеры пропущены");
        }

        List<RoomBoundarySegment> boundaries = RoomBoundaryCollector.Collect(rooms, logger);
        List<RoomOffsetLineCandidate> candidates = RoomOffsetLineBuilder.Build(boundaries, logger);
        List<RoomMergedOffsetLine> merged = RoomOffsetLineMerger.Merge(candidates, logger);

        if (merged.Count == 0 && candidates.Count > 0)
        {
            logger.LogWarning("Merge не дал цепочек при {CandidateCount} кандидатах", candidates.Count);
        }

        if (!TransactionHelper.CreateTransaction(doc, "Room dimensions", () =>
            {
                _ = RoomDimensionService.CreateChains(doc, view, merged, logger);
            }, logger))
        {
            logger.LogWarning("Транзакция размеров помещений не выполнена");
        }

        new UIDocument(doc).Selection.SetElementIds([.. perimeter.Select(e => e.Id)]);
        logger.LogInformation("Выделено наружных элементов: {Count}", perimeter.Count);

        return DimensionResult.Success();
    }


    private static IEnumerable<Room> GetRoomsInView(ViewPlan view, Document doc)
    {
        // ponytail: doc-wide, не view-scoped. View-scoped коллектор теряет помещения,
        // скрытые в VG / отфильтрованные Phase Filter'ом — нас интересуют границы комнат,
        // а не их видимость. Фильтруем по уровню вида (GenLevel) + Area>0 (Not Enclosed отбрасываем).
        ElementId levelId = view.GenLevel?.Id ?? ElementId.InvalidElementId;

        FilteredElementCollector collector = new FilteredElementCollector(doc)
            .OfClass(typeof(SpatialElement))
            .WherePasses(new RoomFilter())
            .WherePasses(new ElementLevelFilter(levelId));

        foreach (SpatialElement spatialElement in collector.Cast<SpatialElement>())
        {
            if (spatialElement is Room { Location: LocationPoint, Area: > 0 } room)
            {
                yield return room;
            }
        }
    }


}

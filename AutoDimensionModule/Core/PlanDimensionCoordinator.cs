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

        logger.LogInformation("=== Auto Dimension: {View}, level={Level} ===", view.Name, view.GenLevel?.Name);

        // Шаг 0: сбор элементов вида
        IList<Element> collected = PlanViewElementCollector.CollectAndPrepare(doc, view, logger);

        logger.LogInformation("Шаг 0: собрано элементов={Count}", collected.Count);

        // Шаг 1: периметр (grid + flood-fill)
        List<Element> perimeter = PerimeterElementFinder.FindPerimeterElements(collected, logger);

        logger.LogInformation("Шаг 1: периметр={Count}", perimeter.Count);

        if (perimeter.Count == 0)
        {
            return DimensionResult.Failure("Наружные элементы периметра не найдены.");
        }

        // Шаг 2a: помещения
        var rooms = GetRoomsInView(view, doc).ToList();
        logger.LogInformation("Шаг 2a: помещений={Count}", rooms.Count);

        if (rooms.Count == 0)
        {
            logger.LogWarning("Помещения на уровне не найдены — размеры пропущены");
        }

        // Шаг 2b: границы
        List<RoomBoundarySegment> boundaries = RoomBoundaryCollector.Collect(rooms, logger);

        // Шаг 2c: линии отступа 750 мм
        List<RoomOffsetLineCandidate> candidates = RoomOffsetLineBuilder.Build(boundaries, logger);

        // Шаг 2d-pre: merge
        List<RoomMergedOffsetLine> merged = RoomOffsetLineMerger.Merge(candidates, logger);

        if (merged.Count == 0 && candidates.Count > 0)
        {
            logger.LogWarning("Merge: 0 цепочек из {CandidateCount} кандидатов", candidates.Count);
        }

        string txName = RoomDimensionService.UseDebugLines ? "Debug dimension lines" : "Room dimensions";

        if (!TransactionHelper.CreateTransaction(doc, txName, () => _ = RoomDimensionService.CreateChains(doc, view, merged, logger), logger))
        {
            logger.LogWarning("Транзакция «{TxName}» не выполнена", txName);
        }

        new UIDocument(doc).Selection.SetElementIds([.. perimeter.Select(e => e.Id)]);
        logger.LogInformation("Выделено периметра: {Count}", perimeter.Count);

        return DimensionResult.Success();
    }


    private static IEnumerable<Room> GetRoomsInView(ViewPlan view, Document doc)
    {
        FilteredElementCollector collector = new FilteredElementCollector(doc)
            .OfClass(typeof(SpatialElement)).WherePasses(new RoomFilter())
            .WherePasses(new ElementLevelFilter(view.GenLevel.Id));

        foreach (SpatialElement spatialElement in collector.Cast<SpatialElement>())
        {
            if (spatialElement is Room { Location: LocationPoint, Area: > 0 } room)
            {
                yield return room;
            }
        }
    }



}

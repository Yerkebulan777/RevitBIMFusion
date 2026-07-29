using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger logger, PlanDimensionOptions? options = null)
{
    private readonly PlanDimensionOptions _options = options ?? PlanDimensionOptions.Default;

    public DimensionResult Execute(ViewPlan view)
    {
        Document doc = view.Document;

        logger.LogInformation("=== Auto Dimension: {View}, level={Level} ===", view.Name, view.GenLevel?.Name);

        GeometryHelper.ClearRoomPolygonCache();

        IList<Element> collected = PlanViewElementCollector.CollectAndPrepare(doc, view, logger);

        logger.LogInformation("Шаг 0: собрано элементов={Count}", collected.Count);

        List<Element> perimeter = PerimeterElementFinder.FindPerimeterElements(collected, logger);

        logger.LogInformation("Шаг 1: периметр={Count}", perimeter.Count);

        if (perimeter.Count == 0)
        {
            return DimensionResult.Failure("Наружные элементы периметра не найдены.");
        }

        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        logger.LogInformation("Шаг 2a: помещений={Count}", rooms.Count);

        if (rooms.Count == 0)
        {
            logger.LogWarning("Помещения на уровне не найдены — размеры пропущены");
        }

        List<RoomBoundarySegment> boundaries = RoomBoundaryCollector.Collect(rooms, logger);

        string txName = _options.UseDebugLines ? "Debug dimension lines" : "Room dimensions";

        if (!TransactionHelper.CreateTransaction(
                doc,
                txName,
                () =>
                {
                    if (_options.UseDebugLines)
                    {
                        _ = PlanDebugGeometryService.Draw(doc, view, boundaries, logger);
                    }
                    else
                    {
                        List<RoomOffsetLineCandidate> candidates = RoomOffsetLineBuilder.Build(boundaries, logger);
                        List<RoomMergedOffsetLine> merged = RoomOffsetLineMerger.Merge(candidates, logger);

                        if (merged.Count == 0 && candidates.Count > 0)
                        {
                            logger.LogWarning("Merge: 0 цепочек из {CandidateCount} кандидатов", candidates.Count);
                        }

                        _ = RoomDimensionService.CreateChains(doc, view, merged, logger);
                    }
                },
                logger))
        {
            logger.LogWarning("Транзакция «{TxName}» не выполнена", txName);
        }

        new UIDocument(doc).Selection.SetElementIds([.. perimeter.Select(e => e.Id)]);
        logger.LogInformation("Выделено периметра: {Count}", perimeter.Count);

        GeometryHelper.LogRoomSideNormalSummary(logger);

        return DimensionResult.Success();
    }
}

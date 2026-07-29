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

        IList<Element> collected = PlanViewElementCollector.CollectAndPrepare(doc, view, logger);

        logger.LogInformation("Шаг 0: собрано элементов={Count}", collected.Count);

        List<Element> perimeter = PerimeterElementFinder.FindPerimeterElements(collected, logger);

        logger.LogInformation("Шаг 1: периметр={Count}", perimeter.Count);

        if (perimeter.Count == 0)
        {
            return DimensionResult.Failure("Наружные элементы периметра не найдены.");
        }

        var rooms = GetRoomsInView(view, doc).ToList();
        logger.LogInformation("Шаг 2a: помещений={Count}", rooms.Count);

        if (rooms.Count == 0)
        {
            logger.LogWarning("Помещения на уровне не найдены — размеры пропущены");
        }

        List<RoomBoundarySegment> boundaries = RoomBoundaryCollector.Collect(rooms, logger);
        List<RoomOffsetLineCandidate> candidates = RoomOffsetLineBuilder.Build(boundaries, logger);
        List<RoomMergedOffsetLine> merged = RoomOffsetLineMerger.Merge(candidates, logger);

        if (merged.Count == 0 && candidates.Count > 0)
        {
            logger.LogWarning("Merge: 0 цепочек из {CandidateCount} кандидатов", candidates.Count);
        }

        string txName = _options.UseDebugLines ? "Debug dimension lines" : "Room dimensions";

        if (!TransactionHelper.CreateTransaction(
                doc,
                txName,
                () =>
                {
                    if (_options.UseDebugLines)
                    {
                        DrawDebugGeometry(doc, view, boundaries, merged);
                    }
                    else
                    {
                        _ = RoomDimensionService.CreateChains(doc, view, merged, logger);
                    }
                },
                logger))
        {
            logger.LogWarning("Транзакция «{TxName}» не выполнена", txName);
        }

        new UIDocument(doc).Selection.SetElementIds([.. perimeter.Select(e => e.Id)]);
        logger.LogInformation("Выделено периметра: {Count}", perimeter.Count);

        return DimensionResult.Success();
    }


    private void DrawDebugGeometry(
        Document doc,
        View view,
        IReadOnlyList<RoomBoundarySegment> boundaries,
        IReadOnlyList<RoomMergedOffsetLine> merged)
    {
        int boundaryLines = PlanDebugLineHelper.DrawLines(
            doc,
            view,
            boundaries.Select(boundary => boundary.Segment),
            PlanDebugLineHelper.BoundaryLineColor,
            logger,
            "Границы помещений");

        logger.LogInformation(
            "Отладка: красных границ={Drawn}/{Total}",
            boundaryLines,
            boundaries.Count);

        int drawnOffset = 0;
        int skippedZeroLength = 0;
        int skippedFewRefs = 0;
        int skippedDraw = 0;

        logger.LogInformation("Шаг 2d: отладочные линии, цепочек={Total}", merged.Count);

        for (int idx = 0; idx < merged.Count; idx++)
        {
            RoomMergedOffsetLine mergedLine = merged[idx];
            RoomChainEvaluation evaluation = RoomDimensionService.EvaluateChain(doc, view, mergedLine, idx, logger);

            switch (evaluation.SkipReason)
            {
                case RoomChainSkipReason.ZeroLength:
                    skippedZeroLength++;
                    continue;
                case RoomChainSkipReason.FewReferences:
                    skippedFewRefs++;
                    continue;
            }

            if (PlanDebugLineHelper.TryDraw(
                    doc,
                    view,
                    evaluation.DimensionLine!,
                    PlanDebugLineHelper.OffsetLineColor,
                    PlanDebugLineHelper.DefaultWeight,
                    logger,
                    $"Цепочка #{idx}"))
            {
                drawnOffset++;
            }
            else
            {
                skippedDraw++;
            }
        }

        logger.LogInformation("Шаг 2d итог: {Created}/{Total}", drawnOffset, merged.Count);

        if (skippedZeroLength + skippedFewRefs + skippedDraw > 0)
        {
            logger.LogWarning(
                "Пропуск: длина=0={ZeroLength}, refs<2={FewRefs}, DetailLine={DrawFailed}",
                skippedZeroLength,
                skippedFewRefs,
                skippedDraw);
        }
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

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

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

        var rooms = GetRoomsInView(view, doc).ToList();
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
                        DrawDebugGeometry(doc, view, boundaries);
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

        return DimensionResult.Success();
    }


    private void DrawDebugGeometry(
        Document doc,
        View view,
        IReadOnlyList<RoomBoundarySegment> boundaries)
    {
        logger.LogInformation(
            "Шаг 2d: отладочные линии, сегментов={Total}, смещение={OffsetMm} мм, merge={MergeMm} мм",
            boundaries.Count,
            PlanDimensionThresholds.DebugBoundaryOffsetMm,
            PlanDimensionThresholds.FinishBoundaryMergeMm);

        // Детерминированный индекс помещения — порядок первого появления в boundaries
        // (обход коллектора стабилен). Стабильный цвет между запусками без зависимости от API ElementId.
        var roomOrder = new Dictionary<ElementId, int>();
        foreach (RoomBoundarySegment boundary in boundaries)
        {
            if (!roomOrder.ContainsKey(boundary.Room.Id))
            {
                roomOrder[boundary.Room.Id] = roomOrder.Count;
            }
        }

        var offsetLines = new List<(Line OffsetLine, Room Room)>();
        int skippedShort = 0;
        int skippedOffset = 0;

        foreach (RoomBoundarySegment boundary in boundaries)
        {
            if (UnitManager.FootToMm(boundary.Segment.Length) < PlanDimensionThresholds.MinBoundarySegmentMm)
            {
                skippedShort++;
                continue;
            }

            Line? offsetLine = PlanDebugLineHelper.TryOffsetSegmentInward(boundary, logger);
            if (offsetLine is null)
            {
                skippedOffset++;
                continue;
            }

            offsetLines.Add((offsetLine, boundary.Room));
        }

        List<MergedLineGroup<Room>> groups = RoomLineMerger.MergeDebugOffsetLines(offsetLines, logger);

        int drawn = 0;
        int skippedDraw = 0;

        foreach (MergedLineGroup<Room> group in groups)
        {
            int roomIndex = DominantRoomIndex(group.Payloads, roomOrder);
            Color color = PlanDebugLineHelper.GetRoomColor(roomIndex);

            if (PlanDebugLineHelper.TryDraw(
                    doc,
                    view,
                    group.MergedSegment,
                    color,
                    PlanDebugLineHelper.DefaultWeight,
                    logger,
                    "Граница помещения"))
            {
                drawn++;
            }
            else
            {
                skippedDraw++;
            }
        }

        logger.LogInformation(
            "Шаг 2d итог: {Created}/{Total} (merge→{Merged} групп), коротких<{MinMm}={Short}",
            drawn,
            groups.Count,
            groups.Count,
            PlanDimensionThresholds.MinBoundarySegmentMm,
            skippedShort);

        if (skippedShort + skippedOffset + skippedDraw > 0)
        {
            logger.LogWarning(
                "Пропуск: короткие<{MinMm}={Short}, offset={OffsetFailed}, DetailLine={DrawFailed}",
                PlanDimensionThresholds.MinBoundarySegmentMm,
                skippedShort,
                skippedOffset,
                skippedDraw);
        }
    }


    /// <summary>Преобладающий индекс комнаты в группе коллинеарных сегментов (для цвета).</summary>
    private static int DominantRoomIndex(IReadOnlyList<Room> rooms, Dictionary<ElementId, int> roomOrder)
    {
        var counts = new Dictionary<int, int>();
        int bestIndex = 0;
        int bestCount = 0;

        foreach (Room room in rooms)
        {
            int idx = roomOrder[room.Id];
            counts.TryGetValue(idx, out int count);
            count++;
            counts[idx] = count;

            if (count > bestCount)
            {
                bestCount = count;
                bestIndex = idx;
            }
        }

        return bestIndex;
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

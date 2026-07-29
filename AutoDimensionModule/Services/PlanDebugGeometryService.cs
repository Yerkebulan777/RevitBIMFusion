using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

/// <summary>Отладочная отрисовка offset-линий границ помещений на плане.</summary>
public static class PlanDebugGeometryService
{
    public static PlanDebugGeometryResult Draw(
        Document doc,
        View view,
        IReadOnlyList<RoomBoundarySegment> boundaries,
        ILogger? logger = null)
    {
        logger?.LogInformation(
            "Шаг 2d: отладочные линии, сегментов={Total}, смещение={OffsetMm} мм, merge={MergeMm} мм",
            boundaries.Count,
            PlanDimensionThresholds.RoomOffsetMm,
            PlanDimensionThresholds.FinishBoundaryMergeMm);

        Dictionary<ElementId, int> roomOrder = BuildRoomOrder(boundaries);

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
            int roomIndex = ResolveDominantRoomIndex(group.Payloads, roomOrder);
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

        logger?.LogInformation(
            "Шаг 2d итог: {Created}/{Total} (merge→{Merged} групп), коротких<{MinMm}={Short}",
            drawn,
            groups.Count,
            groups.Count,
            PlanDimensionThresholds.MinBoundarySegmentMm,
            skippedShort);

        if (skippedShort + skippedOffset + skippedDraw > 0)
        {
            logger?.LogWarning(
                "Пропуск: короткие<{MinMm}={Short}, offset={OffsetFailed}, DetailLine={DrawFailed}",
                PlanDimensionThresholds.MinBoundarySegmentMm,
                skippedShort,
                skippedOffset,
                skippedDraw);
        }

        return new PlanDebugGeometryResult(drawn, groups.Count, skippedShort, skippedOffset, skippedDraw);
    }


    private static Dictionary<ElementId, int> BuildRoomOrder(IReadOnlyList<RoomBoundarySegment> boundaries)
    {
        var roomOrder = new Dictionary<ElementId, int>();

        foreach (RoomBoundarySegment boundary in boundaries)
        {
            if (!roomOrder.ContainsKey(boundary.Room.Id))
            {
                roomOrder[boundary.Room.Id] = roomOrder.Count;
            }
        }

        return roomOrder;
    }


    private static int ResolveDominantRoomIndex(IReadOnlyList<Room> rooms, Dictionary<ElementId, int> roomOrder)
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
}

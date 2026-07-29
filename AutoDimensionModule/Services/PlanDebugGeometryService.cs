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

        int drawn = 0;
        int skippedDraw = 0;
        int skippedShort = 0;
        int skippedOffset = 0;
        int mergedGroupCount = 0;

        foreach (IGrouping<ElementId, RoomBoundarySegment> roomBoundaries in boundaries.GroupBy(static b => b.Room.Id))
        {
            Room room = roomBoundaries.First().Room;
            var offsetLines = new List<(Line OffsetLine, Room Room)>();

            foreach (RoomBoundarySegment boundary in roomBoundaries)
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

                offsetLines.Add((offsetLine, room));
            }

            List<MergedLineGroup<Room>> groups = RoomLineMerger.MergeDebugOffsetLines(offsetLines, logger);
            mergedGroupCount += groups.Count;

            int roomIndex = roomOrder[room.Id];
            Color color = PlanDebugLineHelper.GetRoomColor(roomIndex);

            foreach (MergedLineGroup<Room> group in groups)
            {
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
        }

        logger?.LogInformation(
            "Шаг 2d итог: {Created}/{Total} (merge→{Merged} групп), коротких<{MinMm}={Short}",
            drawn,
            mergedGroupCount,
            mergedGroupCount,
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

        return new PlanDebugGeometryResult(drawn, mergedGroupCount, skippedShort, skippedOffset, skippedDraw);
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
}

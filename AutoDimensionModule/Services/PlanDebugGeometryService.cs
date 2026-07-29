using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Отладочная отрисовка offset-линий на плане (merge finish уже выполнен в collector).</summary>
public static class PlanDebugGeometryService
{
    public static PlanDebugGeometryResult Draw(
        Document doc,
        View view,
        IReadOnlyList<RoomBoundarySegment> boundaries,
        ILogger? logger = null)
    {
        logger?.LogInformation(
            "Шаг 2d: отладочные линии, merge-сегментов={Total}, смещение={OffsetMm} мм",
            boundaries.Count,
            PlanDimensionThresholds.RoomOffsetMm);

        Dictionary<ElementId, int> roomOrder = BuildRoomOrder(boundaries);

        int drawn = 0;
        int skippedDraw = 0;
        int skippedShort = 0;
        int skippedOffset = 0;

        foreach (RoomBoundarySegment boundary in boundaries)
        {
            if (UnitManager.FootToMm(boundary.Segment.Length) < PlanDimensionThresholds.MinBoundarySegmentMm)
            {
                skippedShort++;
                continue;
            }

            Line? offsetLine = RoomOffsetLineBuilder.TryBuildOffsetLine(boundary, logger);
            if (offsetLine is null)
            {
                skippedOffset++;
                continue;
            }

            int roomIndex = roomOrder[boundary.Room.Id];
            Color color = PlanDebugLineHelper.GetRoomColor(roomIndex);

            if (PlanDebugLineHelper.TryDraw(
                    doc,
                    view,
                    offsetLine,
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
            "Шаг 2d итог: {Created}/{Total}, коротких<{MinMm}={Short}",
            drawn,
            boundaries.Count,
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

        return new PlanDebugGeometryResult(drawn, boundaries.Count, skippedShort, skippedOffset, skippedDraw);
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

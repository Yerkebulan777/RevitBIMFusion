using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Text;

namespace AutoDimensionModule.Services;

internal static class RoomDimensionService
{
    public static int DrawDebugLines(Document doc, View view, IReadOnlyList<RoomLine> lines, ILogger? logger = null)
    {
        Dictionary<ElementId, int> roomOrder = BuildRoomOrder(lines);

        int drawn = 0;

        for (int index = 0; index < lines.Count; index++)
        {
            RoomLine line = lines[index];

            if (!TryBuildDimensionLine(view, line, out Line dimLine))
            {
                continue;
            }

            int roomIndex = roomOrder[line.Rooms[0].Id];
            Color color = line.Rooms.Count > 1
                ? PlanDebugLineHelper.MergedRoomColor
                : PlanDebugLineHelper.GetRoomColor(roomIndex);

            if (PlanDebugLineHelper.TryDraw(
                    doc,
                    view,
                    dimLine,
                    color,
                    PlanDebugLineHelper.DefaultWeight,
                    logger,
                    out ElementId detailLineId,
                    "room-линии: комната"))
            {
                LogDrawnLine(logger, detailLineId, line);
                drawn++;
            }
        }

        logger?.LogDebug("room-линии: нарисовано {Drawn}/{Total}", drawn, lines.Count);

        if (drawn == 0 && lines.Count > 0)
        {
            logger?.LogWarning("room-линии: все отклонены DetailLine API");
        }

        return drawn;
    }

    private static void LogDrawnLine(ILogger? logger, ElementId detailLineId, RoomLine line)
    {
        double lengthMm = UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin);
        double minMm = DimensionThresholds.MinLengthMmForWeight(line.Weight);

        logger?.LogDebug(
            "room-line DetailLine={DetailLine} weight={Weight} lenMm={LengthMm} minMm={MinMm} rooms=[{Rooms}] segs=[{Segments}]",
            detailLineId,
            line.Weight,
            lengthMm,
            minMm,
            FormatRoomIds(line.Rooms),
            FormatSegments(line.Segments));
    }

    private static string FormatRoomIds(IReadOnlyList<Room> rooms)
    {
        if (rooms.Count == 0)
        {
            return string.Empty;
        }

        var text = new StringBuilder();
        for (int index = 0; index < rooms.Count; index++)
        {
            if (index > 0)
            {
                _ = text.Append(',');
            }

            _ = text.Append(rooms[index].Id);
        }

        return text.ToString();
    }

    private static string FormatSegments(IReadOnlyList<RoomBoundarySegment> segments)
    {
        if (segments.Count == 0)
        {
            return string.Empty;
        }

        var text = new StringBuilder();
        for (int index = 0; index < segments.Count; index++)
        {
            if (index > 0)
            {
                _ = text.Append(',');
            }

            RoomBoundarySegment segment = segments[index];
            _ = text.Append(segment.BoundaryElementId);
            _ = text.Append(':');
            _ = text.Append(segment.Weight);
        }

        return text.ToString();
    }

    private static Dictionary<ElementId, int> BuildRoomOrder(IReadOnlyList<RoomLine> lines)
    {
        var roomOrder = new Dictionary<ElementId, int>();

        foreach (RoomLine line in lines)
        {
            ElementId roomId = line.Rooms[0].Id;

            if (!roomOrder.ContainsKey(roomId))
            {
                roomOrder[roomId] = roomOrder.Count;
            }
        }

        return roomOrder;
    }

    private static bool TryBuildDimensionLine(View view, RoomLine line, out Line dimLine)
    {
        dimLine = null!;

        double span = line.AlongMax - line.AlongMin;

        if (span < 1e-9)
        {
            return false;
        }

        // Продольные пределы финальные: merge сначала выполняется внутри Room.Id,
        // затем между помещениями без отсева между стадиями.
        dimLine = CanonicalLineBuilder.Build(
            TopologyXyz.ToXyz(line.Direction),
            TopologyXyz.ToXyz(line.Perpendicular),
            line.AlongMin,
            line.AlongMax,
            line.PerpOffset,
            view.Origin.Z);
        return true;
    }
}

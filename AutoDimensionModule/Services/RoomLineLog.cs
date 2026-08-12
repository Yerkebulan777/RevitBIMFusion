using System.Text;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineLog
{
    public static string Rooms(IReadOnlyList<Room> rooms)
    {
        var text = new StringBuilder();
        AppendRooms(text, rooms);
        return text.ToString();
    }

    public static string Segments(IReadOnlyList<RoomBoundarySegment> segments)
    {
        var text = new StringBuilder();
        AppendSegments(text, segments);
        return text.ToString();
    }

    public static void Append(StringBuilder lines, RoomLine line, string reason = "")
    {
        if (reason.Length > 0)
        {
            _ = lines.Append(reason).Append(' ');
        }

        _ = lines.Append("weight=").Append(line.Weight);
        _ = lines.Append(" lenMm=").Append(UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin));
        _ = lines.Append(" matMm=").Append(UnitManager.FootToWholeMm(line.MaterialLength));
        _ = lines.Append(" minMm=").Append(DimensionThresholds.MinLengthMmForWeight(line.Weight));
        _ = lines.Append(" rooms=[");
        AppendRooms(lines, line.Rooms);
        _ = lines.Append("] segs=[");
        AppendSegments(lines, line.Segments);
        _ = lines.Append("]\n");
    }

    public static void LogDrops(ILogger? logger, StringBuilder drops)
    {
        if (drops.Length == 0)
        {
            return;
        }

        logger?.LogDebug("room-drop:\n{Lines}", drops);
    }

    private static void AppendRooms(StringBuilder text, IReadOnlyList<Room> rooms)
    {
        for (int index = 0; index < rooms.Count; index++)
        {
            if (index > 0)
            {
                _ = text.Append(',');
            }

            _ = text.Append(rooms[index].Id);
        }
    }

    private static void AppendSegments(StringBuilder text, IReadOnlyList<RoomBoundarySegment> segments)
    {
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
    }
}

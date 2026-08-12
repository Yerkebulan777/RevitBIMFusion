using System.Text;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineLog
{
    public static string Format(RoomLine line)
    {
        var text = new StringBuilder();
        _ = text.Append("weight=").Append(line.Weight);
        _ = text.Append(" lenMm=").Append(UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin));
        _ = text.Append(" minMm=").Append(DimensionThresholds.MinLengthMmForWeight(line.Weight));
        _ = text.Append(" rooms=[").Append(Rooms(line.Rooms)).Append(']');
        _ = text.Append(" segs=[").Append(Segments(line.Segments)).Append(']');
        return text.ToString();
    }

    public static string Rooms(IReadOnlyList<Room> rooms)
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

    public static string Segments(IReadOnlyList<RoomBoundarySegment> segments)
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

    public static void Append(StringBuilder lines, string reason, RoomLine line)
    {
        if (reason.Length > 0)
        {
            _ = lines.Append(reason).Append(' ');
        }

        _ = lines.Append(Format(line)).Append('\n');
    }
}

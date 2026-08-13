using System.Text;
using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;

namespace AutoDimensionModule.Services;

internal static class RoomLineLog
{
    public static void AppendId(StringBuilder ids, ElementId id) => AppendToken(ids, id);

    public static void AppendId(StringBuilder ids, long id) => AppendToken(ids, id);

    // Ray-fallback (6.4): id стены + дистанция до её грани вдоль луча в целых мм.
    public static void AppendIdWithMm(StringBuilder ids, ElementId id, double distanceMm)
    {
        if (ids.Length > 0)
        {
            _ = ids.Append(',');
        }

        _ = ids.Append(id).Append('(').Append((int)Math.Round(distanceMm)).Append(')');
    }

    public static void AppendLineIds(StringBuilder ids, RoomLine line)
    {
        var seen = new HashSet<ElementId>();
        foreach (RoomBoundarySegment segment in line.Segments)
        {
            if (seen.Add(segment.BoundaryElementId))
            {
                AppendId(ids, segment.BoundaryElementId);
            }
        }
    }

    public static void LogIds(
        ILogger? logger, string title, int count, StringBuilder ids, LogLevel level = LogLevel.Debug)
    {
        if (count == 0)
        {
            return;
        }

        logger?.Log(level, "{Title} {Count}: {Ids}", title, count, ids);
    }

    private static void AppendToken(StringBuilder ids, object token)
    {
        if (ids.Length > 0)
        {
            _ = ids.Append(',');
        }

        _ = ids.Append(token);
    }
}

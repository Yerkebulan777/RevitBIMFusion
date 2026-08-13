using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using System.Text;

namespace AutoDimensionModule.Services;

internal static class RoomLineLog
{
    public static void AppendId(StringBuilder ids, ElementId id) => AppendToken(ids, id);

    public static void AppendId(StringBuilder ids, long id) => AppendToken(ids, id);

    public static void AppendId(StringBuilder ids, string id) => AppendToken(ids, id);

    // Id + характерная длина в целых мм: дистанция луча (ray-fallback) или длина снятой грани (2.8).
    public static void AppendIdWithMm(StringBuilder ids, ElementId id, double distanceMm)
    {
        AppendToken(ids, id);
        _ = ids.Append(" (").Append((int)Math.Round(distanceMm)).Append(" mm)");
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

    public static string FormatRoomNumber(Room room)
    {
        string number = room.Number;
        return "Room " + (string.IsNullOrWhiteSpace(number) ? room.Id.ToString() : number);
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

    public static void AppendRoomPass(
        StringBuilder passes,
        string roomLabel,
        int segments,
        int finish,
        int keptAfterCull,
        int localMerged,
        int cornerHits,
        int cornerStubs,
        int shortCulled,
        StringBuilder shortIds,
        int longInvisibleCulled,
        StringBuilder longInvisibleIds,
        int contourGaps,
        StringBuilder gapIds,
        int hiddenShort,
        StringBuilder hiddenIds,
        int rayResolved,
        StringBuilder rayIds,
        int noId,
        bool emptyIfc,
        bool openIfc)
    {
        if (passes.Length > 0)
        {
            _ = passes.AppendLine();
        }

        _ = passes.AppendLine();
        _ = passes.Append("  ").Append(roomLabel).AppendLine();

        if (emptyIfc)
        {
            _ = passes.AppendLine("    no IFC contour");
            return;
        }

        if (openIfc)
        {
            _ = passes.AppendLine("    open IFC loop");
        }

        _ = passes.Append("    ").Append(segments)
            .Append(" segments → ").Append(finish)
            .Append(" finish lines (02) → ").Append(keptAfterCull)
            .Append(" after cull → ").Append(localMerged)
            .AppendLine(" after local merge");

        if (cornerHits > 0 || cornerStubs > 0)
        {
            _ = passes.Append("    corners: ").Append(cornerHits)
                .Append(" ends extended, ").Append(cornerStubs)
                .AppendLine(" stubs dropped");
        }

        AppendTail(passes, "short", shortCulled, shortIds);
        AppendTail(passes, "long invisible", longInvisibleCulled, longInvisibleIds);
        AppendTail(passes, "contour gaps", contourGaps, gapIds);
        AppendTail(passes, "hidden short", hiddenShort, hiddenIds);
        AppendTail(passes, "ray", rayResolved, rayIds);

        if (noId > 0)
        {
            _ = passes.Append("    missing element id: ").Append(noId).AppendLine();
        }
    }

    private static void AppendTail(StringBuilder passes, string title, int count, StringBuilder ids)
    {
        if (count == 0)
        {
            return;
        }

        _ = passes.Append("    ").Append(title).Append(": ").Append(count);
        if (ids.Length > 0)
        {
            _ = passes.Append(" [").Append(ids).Append(']');
        }

        _ = passes.AppendLine();
    }

    private static void AppendToken(StringBuilder ids, object token)
    {
        if (ids.Length > 0)
        {
            _ = ids.Append(", ");
        }

        _ = ids.Append(token);
    }
}

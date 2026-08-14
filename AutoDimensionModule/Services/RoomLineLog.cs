using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using System.Text;

namespace AutoDimensionModule.Services;

internal sealed class RoomLineIds
{
    private readonly List<string> _ids = [];

    public int Count => _ids.Count;

    public void Add(ElementId id) => _ids.Add(id.ToString());

    public void Add(long id) => _ids.Add(id.ToString());

    public void Add(string token) => _ids.Add(token);

    public void AddWithMm(ElementId id, double distanceMm) =>
        _ids.Add(id + " (" + (int)Math.Round(distanceMm) + " mm)");

    public void AddLine(RoomLine line)
    {
        var seen = new HashSet<ElementId>();
        foreach (RoomBoundarySegment segment in line.Segments)
        {
            if (seen.Add(segment.BoundaryElementId))
            {
                Add(segment.BoundaryElementId);
            }
        }
    }

    public void AddOpenEnd(long elementId, int lengthMm, string side) =>
        _ids.Add(elementId + " (" + lengthMm + " mm, " + side + ")");

    public void Clear() => _ids.Clear();

    public override string ToString() => string.Join(", ", _ids);
}

internal static class RoomLineLog
{
    public static string FormatRoomNumber(Room room)
    {
        string number = room.Number;
        return "Room " + (string.IsNullOrWhiteSpace(number) ? room.Id.ToString() : number);
    }

    public static void LogIds(
        ILogger? logger, string title, int count, RoomLineIds ids, LogLevel level = LogLevel.Debug)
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
        int afterLocalMerge,
        int cornerHits,
        int cornerStubs,
        RoomLineIds shortIds,
        RoomLineIds invisibleIds,
        RoomLineIds gapIds,
        RoomLineIds rayIds,
        RoomLineIds prevIds,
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
            .Append(" finish lines (02) → ").Append(afterLocalMerge)
            .AppendLine(" after local merge");

        if (cornerHits > 0 || cornerStubs > 0)
        {
            _ = passes.Append("    corners: ").Append(cornerHits)
                .Append(" ends extended, ").Append(cornerStubs)
                .AppendLine(" stubs dropped");
        }

        AppendTail(passes, "short", shortIds);
        AppendTail(passes, "invisible", invisibleIds);
        AppendTail(passes, "contour gaps", gapIds);
        AppendTail(passes, "ray", rayIds);
        AppendTail(passes, "prev", prevIds);

        if (noId > 0)
        {
            _ = passes.Append("    missing element id: ").Append(noId).AppendLine();
        }
    }

    private static void AppendTail(StringBuilder passes, string title, RoomLineIds ids)
    {
        if (ids.Count == 0)
        {
            return;
        }

        _ = passes.Append("    ").Append(title).Append(": ").Append(ids.Count)
            .Append(" [").Append(ids).Append(']').AppendLine();
    }
}

using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Settings;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Rooms;

internal static class RoomLineWallExtender
{
    public static List<DimLine> ExtendLinesToWallsAndGrids(
        IReadOnlyList<DimLine> lines,
        IReadOnlyList<PlanWallAxes.Axis> grids,
        DimLineContext context)
    {
        RoomLineReach.Limits limits = RoomLineReach.Limits.FromThresholds();
        var targets = new RoomLineReach.ReachTargets(grids, context.WallAxes, context.ColumnCenters);
        var extended = new List<DimLine>(lines.Count);

        foreach (DimLine line in lines)
        {
            if (!RoomLineReach.CanExtend(line))
            {
                LogExtension(line, "none noweight " + line.Weight);
                extended.Add(line);
                continue;
            }

            (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(line, targets, limits);
            (moved, IReadOnlyList<RoomRef> entered) = RoomLineReach.WithEnteredRooms(line, moved, context.RoomOutlines.Values);
            if (hosts.Count == 0 || entered.Count > 0)
            {
                // Only the lines that need a look: no target found, or the tail entered a room.
                // Adopted hosts of successful reaches are already visible as "+id:reach" in the snapshot Δids rows.
                bool grew = moved.AlongMin < line.AlongMin || moved.AlongMax > line.AlongMax;
                string outcome = hosts.Count == 0 ? (grew ? "wall-end" : "none nomatch") : "+" + string.Join(",", hosts.OrderBy(static id => id))
                    + (entered.Count == 0 ? string.Empty : " room +" + string.Join(",", entered.Select(static room => ElementIdHelper.GetRaw(room.Id))));
                LogExtension(line, outcome);
            }

            extended.Add(context.PrepareAndScoreLine(WithReachHosts(moved, hosts)));
        }

        return extended;
    }

    private static void LogExtension(DimLine line, string outcome)
    {
        if (line.TraceId != 0)
        {
            DimLineJournal.LogStageMessage(DimLineStyles.Extend, "#" + line.TraceId + " reach " + outcome);
        }
    }

    private static DimLine WithReachHosts(DimLine line, List<long> hosts)
    {
        if (hosts.Count == 0)
        {
            return line;
        }

        var witnesses = new SortedSet<long>(line.DimensionElementIds);
        witnesses.UnionWith(hosts);
        DimLine adopted = line.WithAdopted(hosts.Select(ElementIdHelper.Create), "reach");
        return witnesses.Count == line.DimensionElementIds.Count
            ? adopted
            : adopted with { DimensionElementIds = [.. witnesses] };
    }
}


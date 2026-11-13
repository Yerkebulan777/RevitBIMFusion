using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Stage 09: hands the parallel-wall Ids of each room line to the nearest parallel line that fully covers it within
/// <see cref="DimensionThresholds.SmallRoomIdHandOffMm"/>: a line of another room for rooms up to the pair threshold,
/// a perimeter line for bigger rooms. Without such a line the Ids stay. Lines are visited in room/line order: a line that
/// received Ids does not donate, a line that donated does not receive.
/// </summary>
internal static class RoomIdHandOff
{
    private readonly record struct Slot(List<DimLine> Owner, int Index)
    {
        public DimLine Line => Owner[Index];
    }

    public static (List<List<DimLine>> Rooms, List<DimLine> Perimeter) Apply(
        IReadOnlyList<List<DimLine>> rooms,
        IReadOnlyList<DimLine> perimeter,
        DimLineContext context)
    {
        List<DimLine>[] result = [.. rooms.Select(static lines => new List<DimLine>(lines))];
        List<DimLine> perimeterResult = [.. perimeter];
        var donated = new HashSet<Slot>();
        var received = new HashSet<Slot>();
        Slot[] roomSlots = [.. result.SelectMany(Slots)];
        Slot[] perimeterSlots = [.. Slots(perimeterResult)];
        for (int roomIndex = 0; roomIndex < result.Length; roomIndex++)
        {
            List<DimLine> roomLines = result[roomIndex];
            bool small = RoomBoundaryFilter.MaxRoomAreaM2(roomLines) <= DimensionThresholds.SmallRoomWinnerKeepIdsMaxAreaM2;
            for (int lineIndex = 0; lineIndex < roomLines.Count; lineIndex++)
            {
                var slot = new Slot(roomLines, lineIndex);
                if (received.Contains(slot))
                {
                    continue;
                }

                DimLine line = slot.Line;
                HashSet<long> all = line.BoundaryRawIds;
                HashSet<long> ids = [.. all.Where(raw => IsParallelWall(line, context.Own[raw]))];
                // A line left without any Id would keep the weight of a wall it no longer owns, and an oblique wall would be dropped
                // by the PerpendicularOnly cleanup instead of handed over: both cases keep their Ids.
                if (ids.Count == 0 || ids.Count == all.Count || all.Any(raw => HasObliqueAxis(line, context.Own[raw])))
                {
                    continue;
                }

                PlanWallAxes.Axis[] handedWalls = [.. ids.SelectMany(raw => context.Own[raw])];
                Slot? target = FindTarget(line, small ? roomSlots : perimeterSlots, slot, small, donated, handedWalls);
                if (target is not { } found)
                {
                    continue;
                }

                DimLine receiver = found.Line;
                found.Owner[found.Index] = context.PrepareAndScoreLine(receiver.WithAdoptedVotes(ids, line, "small-room"));
                roomLines[lineIndex] = context.PrepareAndScoreLine(line.KeepBoundaryIds(raw => !ids.Contains(raw)) with { PerpendicularOnly = true });
                donated.Add(slot);
                received.Add(found);
                DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "#" + line.TraceId + ">#" + receiver.TraceId
                    + " ids " + string.Join(",", ids.OrderBy(static id => id)));
            }
        }

        return ([.. result], perimeterResult);
    }

    private static IEnumerable<Slot> Slots(List<DimLine> list) => list.Select((_, index) => new Slot(list, index));

    private static bool HasObliqueAxis(DimLine line, IEnumerable<PlanWallAxes.Axis> axes)
        => axes.Any(axis => !VectorHelper.IsParallel(line.Direction, axis.Direction) && !SegmentMergePredicate.ArePerpendicular(line.Direction, axis.Direction));

    private static bool IsParallelWall(DimLine owner, IEnumerable<PlanWallAxes.Axis> axes)
    {
        XYZ[] directions = [.. axes.Select(static axis => axis.Direction)];
        return directions.Length > 0 && directions.All(direction => VectorHelper.IsParallel(owner.Direction, direction));
    }

    // ProjectInto expresses the candidate in the line's frame, so |perp - PerpOffset| is the true gap even for mirrored normals.
    // The receiver must also keep every handed wall within OwnWallMaxMm of its axis, measured as in the pair pass and stage 10.
    private static Slot? FindTarget(
        DimLine line, Slot[] candidates, Slot self, bool otherRoomOnly, HashSet<Slot> donated, IReadOnlyList<PlanWallAxes.Axis> handedWalls)
    {
        Slot? best = null;
        DimLine? bestLine = null;
        double bestMm = double.MaxValue;
        foreach (Slot candidate in candidates)
        {
            DimLine other = candidate.Line;
            if (!VectorHelper.IsParallel(line.Direction, other.Direction) || donated.Contains(candidate)
                || (otherRoomOnly && ReferenceEquals(candidate.Owner, self.Owner)))
            {
                continue;
            }

            (double alongMin, double alongMax, double perp) = other.ProjectInto(line);
            double gapMm = UnitManager.FootToWholeMm(Math.Abs(perp - line.PerpOffset));
            bool covers = UnitManager.FootToWholeMm(alongMin - line.AlongMin) <= 0
                && UnitManager.FootToWholeMm(line.AlongMax - alongMax) <= 0;
            if (covers && gapMm <= DimensionThresholds.SmallRoomIdHandOffMm
                && (gapMm < bestMm || (gapMm == bestMm && other.TraceId < bestLine!.TraceId))
                && !(otherRoomOnly && RoomLineMerger.SharesRoom(line, other))
                && PlanWallAxes.FindOwnWallBeyondLimit(handedWalls, other.ShiftNormal, other.PerpOffset, DimensionThresholds.OwnWallMaxMm) is null)
            {
                best = candidate;
                bestLine = other;
                bestMm = gapMm;
            }
        }

        return best;
    }
}

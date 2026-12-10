using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Stage 09: hands the parallel-wall Ids of each room line (wall by wall, to the line nearest to that wall) to a parallel line that fully covers it within
/// <see cref="DimensionThresholds.ParallelWallAxisMaxMm"/>: any other line for rooms up to the pair threshold,
/// a line without rooms (perimeter) for bigger rooms. Without such a line the Ids stay. Lines are visited in room/line order: a line that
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
        Slot[] perimeterSlots = [.. Slots(perimeterResult)];
        Slot[] smallRoomSlots = [.. result.SelectMany(Slots), .. perimeterSlots];
        for (int roomIndex = 0; roomIndex < result.Length; roomIndex++)
        {
            List<DimLine> roomLines = result[roomIndex];
            bool small = RoomIsoperimetricArea.Classify(RoomBoundaryFilter.MaxRoomAreaM2(roomLines)) == RoomSize.Small;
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
                if (ids.Count == 0)
                {
                    continue;
                }

                // A line left without any Id would keep the weight of a wall it no longer owns, and an oblique wall would be dropped
                // by the PerpendicularOnly cleanup instead of handed over: both cases keep their Ids.
                if (ids.Count == all.Count || all.Any(raw => HasObliqueAxis(line, context.Own[raw])))
                {
                    Log(line, "kept ids: " + (ids.Count == all.Count ? "all ids are parallel walls" : "has an oblique wall"));
                    continue;
                }

                // Each parallel wall goes to its own nearest receiver, so walls on both sides of the line can reach different lines.
                var picks = new List<(Slot Target, long Raw)>();
                foreach (long raw in ids)
                {
                    (Slot? target, string why) = FindTarget(
                        line, small ? smallRoomSlots : perimeterSlots, slot, donated, context.Own, context.Own[raw], picks);
                    if (target is { } found)
                    {
                        picks.Add((found, raw));
                    }
                    else if (why.Length > 0)
                    {
                        Log(line, "wall " + raw + " kept: " + why);
                    }
                }

                IGrouping<Slot, long>[] handed = [.. picks.GroupBy(static pick => pick.Target, static pick => pick.Raw)];
                if (handed.Length == 0)
                {
                    continue;
                }

                HashSet<long> moved = [.. handed.SelectMany(static group => group)];
                foreach (IGrouping<Slot, long> group in handed)
                {
                    Slot found = group.Key;
                    found.Owner[found.Index] = context.PrepareAndScoreLine(found.Line.WithAdoptedVotes([.. group], line, "small-room"));
                    received.Add(found);
                }

                DimLine rest = line.KeepBoundaryIds(raw => !moved.Contains(raw));
                roomLines[lineIndex] = context.PrepareAndScoreLine(moved.Count == ids.Count ? rest with { PerpendicularOnly = true } : rest);
                donated.Add(slot);
                DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "#" + line.TraceId + ">"
                    + string.Join(" ", handed.Select(static g => "#" + g.Key.Line.TraceId + " ids " + string.Join(",", g.OrderBy(static id => id)))));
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
    // The receiver must also keep the handed wall (including across opposite sides of its axis) within OwnWallMaxMm;
    // among suitable lines the one closest to the wall wins (ties: closest to the line, then lower TraceId).
    private static (Slot? Target, string Why) FindTarget(
        DimLine line, Slot[] candidates, Slot self, HashSet<Slot> donated,
        ILookup<long, PlanWallAxes.Axis> own, IEnumerable<PlanWallAxes.Axis> wall,
        IReadOnlyList<(Slot Target, long Raw)> picks)
    {
        PlanWallAxes.Axis[] wallAxes = [.. wall];
        Slot? best = null;
        (double Wall, double Line, long Trace) bestKey = default;
        int parallel = 0, notCovering = 0, tooFar = 0, wallTooFar = 0;
        double shortfallMm = double.MaxValue;
        foreach (Slot candidate in candidates)
        {
            DimLine other = candidate.Line;
            if (!VectorHelper.IsParallel(line.Direction, other.Direction) || donated.Contains(candidate) || candidate.Equals(self))
            {
                continue;
            }

            parallel++;
            (double alongMin, double alongMax, double perp) = other.ProjectInto(line);
            double gapMm = UnitManager.FootToWholeMm(Math.Abs(perp - line.PerpOffset));
            double missMm = Math.Max(UnitManager.FootToWholeMm(alongMin - line.AlongMin), UnitManager.FootToWholeMm(line.AlongMax - alongMax));
            if (missMm > DimensionThresholds.HandOffCoverToleranceMm)
            {
                notCovering++;
                shortfallMm = Math.Min(shortfallMm, missMm);
            }
            else if (gapMm > DimensionThresholds.ParallelWallAxisMaxMm)
            {
                tooFar++;
            }
            else
            {
                PlanWallAxes.Axis[] receiverWalls = [.. other.BoundaryRawIds
                    .Concat(picks.Where(pick => pick.Target.Equals(candidate)).Select(static pick => pick.Raw))
                    .SelectMany(id => own[id])];
                double spanBefore = PlanWallAxes.OppositeSpan(receiverWalls, other.ShiftNormal, other.PerpOffset);
                double spanAfter = PlanWallAxes.OppositeSpan(receiverWalls.Concat(wallAxes), other.ShiftNormal, other.PerpOffset);
                bool handedTooFar = wallAxes.Any(axis => !PlanWallAxes.IsWithinWallAxisLimit(
                    PlanWallAxes.CalculateWallGap(axis, other.ShiftNormal, other.PerpOffset),
                    DimensionThresholds.OwnWallMaxMm));
                if (handedTooFar || PlanWallAxes.WidensSpanBeyondLimit(spanBefore, spanAfter, DimensionThresholds.OwnWallMaxMm))
                {
                    wallTooFar++;
                }
                else
                {
                    double wallMm = UnitManager.FootToWholeMm(wallAxes.Max(axis => PlanWallAxes.CalculateWallGap(axis, other.ShiftNormal, other.PerpOffset)));
                    (double, double, long) key = (wallMm, gapMm, other.TraceId);
                    if (best is null || key.CompareTo(bestKey) < 0)
                    {
                        best = candidate;
                        bestKey = key;
                    }
                }
            }
        }

        if (best is not null || (parallel > 0 && notCovering == 0 && wallTooFar == 0))
        {
            return (best, string.Empty);
        }

        string why = parallel == 0
            ? "no free parallel line"
            : parallel + " parallel: not covering " + notCovering + (notCovering > 0 ? " (min miss " + shortfallMm + " mm)" : "")
                + ", gap>" + DimensionThresholds.ParallelWallAxisMaxMm + " " + tooFar + ", wall>" + DimensionThresholds.OwnWallMaxMm + " " + wallTooFar;
        return (best, why);
    }

    private static void Log(DimLine line, string message)
        => DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "#" + line.TraceId + " hand-off " + message);
}

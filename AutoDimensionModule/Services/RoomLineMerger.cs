using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineMerger
{
    // Индекс покрывает и утроенный потолок, иначе такая пара не попадёт в кандидаты.
    private static double MergeEnvelopeFt => UnitManager.MmToFoot(Math.Max(
        DimensionThresholds.HoleCollinearMergeGap,
        DimensionThresholds.MergePerpGapCeilingMm * DimensionThresholds.SharedRoomSameWeightPerpFactor));

    internal static double ResolveCollinearGapFt(DimLine left, DimLine right)
    {
        if (left.Weight != BoundaryWeight.RoomHole && right.Weight != BoundaryWeight.RoomHole)
        {
            return UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
        }

        // Δcollinear-порог пары с RoomHole = 3000 мм
        return UnitManager.MmToFoot(DimensionThresholds.HoleCollinearMergeGap);
    }

    // Δperp-порог пары — по средней длине: ступени ResolveMergePerpGapMm.
    // crossMerge и общее помещение с одинаковым весом — ступень ×3.
    private static double ResolvePerpGapFt(DimLine left, DimLine right, bool crossMerge)
    {
        double averageLengthMm = UnitManager.FootToMm((left.Length + right.Length) / 2.0);
        bool sharedRoomSameWeight = crossMerge && ShareRoomAndWeight(left, right);
        return UnitManager.MmToFoot(DimensionThresholds.ResolveMergePerpGapMm(averageLengthMm, sharedRoomSameWeight));
    }

    private static bool ShareRoomAndWeight(DimLine left, DimLine right)
    {
        if (left.Weight != right.Weight)
        {
            return false;
        }

        IReadOnlyList<RoomRef> rightRooms = right.Rooms;
        return left.Rooms.Any(room => rightRooms.Any(other => other.Id == room.Id));
    }

    public static List<DimLine> MergeInsideRoom(IReadOnlyList<DimLine> roomLines)
    {
        (List<DimLine> visibleLines, List<DimLine> invisibleLines) = SeparateInvisible(roomLines);
        List<DimLine> localMerged = MergeCore(visibleLines, crossMerge: false);
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    // Invisible в склейку не входят и возвращаются как были.
    public static List<DimLine> Merge(IReadOnlyList<DimLine> rawLines, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        (List<DimLine> visibleLines, List<DimLine> invisibleLines) = SeparateInvisible(rawLines);
        visibleLines.Sort((left, right) => left.Weight.CompareTo(right.Weight));
        List<DimLine> merged = MergeCore(visibleLines, crossMerge: true);
        merged = RoomBoundaryFilter.MergeNested(merged);
        merged.AddRange(invisibleLines);
        for (int index = 0; index < merged.Count; index++)
        {
            merged[index] = RoomHolePairResolver.Measure(merged[index], walls);
        }

        return merged;
    }

    private static List<DimLine> MergeCore(IReadOnlyList<DimLine> rawLines, bool crossMerge)
        => MergeGreedy(
            rawLines,
            MergeEnvelopeFt,
            (left, right) => IsMergePair(left, right, crossMerge),
            (left, right) => MergePair(left, right, applyMinimumOffset: crossMerge));

    // Жадная склейка до неподвижной точки: линия idx поглощает кандидатов по возрастанию индекса,
    // после склейки смотрим только other > last. Кандидаты — из индекса конвертов с запасом padFt.
    internal static List<DimLine> MergeGreedy(
        IReadOnlyList<DimLine> rawLines,
        double padFt,
        Func<DimLine, DimLine, bool> isPair,
        Func<DimLine, DimLine, DimLine> merge)
    {
        var lines = new List<DimLine>(rawLines);
        int count = lines.Count;
        bool[] alive = [.. Enumerable.Repeat(true, count)];
        var near = new List<int>();
        bool mergedAny = true;
        while (mergedAny)
        {
            mergedAny = false;
            var index = new PlanXyIndex(padFt);
            for (int i = 0; i < count; i++)
            {
                if (alive[i])
                {
                    index.Add(i, Envelope(lines[i], padFt));
                }
            }

            for (int idx = 0; idx < count; idx++)
            {
                if (!alive[idx])
                {
                    continue;
                }

                int last = idx;
                while (TryTake(index, idx, last, out int other))
                {
                    lines[idx] = merge(lines[idx], lines[other]);
                    alive[other] = false;
                    mergedAny = true;
                    last = other;
                }
            }
        }

        return [.. lines.Where((_, i) => alive[i])];

        bool TryTake(PlanXyIndex index, int idx, int last, out int other)
        {
            near.Clear();
            index.Visit(Envelope(lines[idx], padFt), candidate =>
            {
                if (candidate > idx && alive[candidate])
                {
                    near.Add(candidate);
                }
            });
            near.Sort();
            foreach (int candidate in near)
            {
                if (candidate > last && alive[candidate] && isPair(lines[idx], lines[candidate]))
                {
                    other = candidate;
                    return true;
                }
            }

            other = 0;
            return false;
        }
    }

    internal static XyBox Envelope(DimLine line, double padFt) => RoomLineCornerJoin.PaddedEnvelope(line.Span, padFt);

    // Вес — наивысший приоритет сегментов: Invisible значит все грани Invisible.
    private static (List<DimLine> Visible, List<DimLine> Invisible) SeparateInvisible(IReadOnlyList<DimLine> lines)
    {
        var visible = new List<DimLine>(lines.Count);
        var invisible = new List<DimLine>();

        foreach (DimLine line in lines)
        {
            if (line.Weight == BoundaryWeight.Invisible)
            {
                invisible.Add(line);
            }
            else
            {
                visible.Add(line);
            }
        }

        return (visible, invisible);
    }


    // Допуск пары: параллельность и сонаправленные нормали (IsAlmostEqualTo 1e-9), Δperp по средней длине,
    // along-gap. Пороги: ResolveCollinearGapFt (×3 с RoomHole) / ResolvePerpGapFt по средней длине.
    private static bool IsMergePair(DimLine left, DimLine right, bool crossMerge)
    {
        DimLine frame = left;
        DimLine item = right;

        if (right.Length > left.Length)
        {
            frame = right;
            item = left;
        }

        if (!VectorHelper.IsParallel(frame.Direction, item.Direction))
        {
            return false;
        }

        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = item.ProjectInto(frame);

        double perpGap = Math.Abs(frame.PerpOffset - itemPerpOffset);
        double itemOvershoot = itemAlongMin - frame.AlongMax;
        double frameOvershoot = frame.AlongMin - itemAlongMax;
        double alongGap = Math.Max(0, Math.Max(itemOvershoot, frameOvershoot));

        bool coDirectional = VectorHelper.AreCoDirectional(frame.Perpendicular, item.Perpendicular);
        double alongMax = ResolveCollinearGapFt(left, right);
        double perpMax = ResolvePerpGapFt(left, right, crossMerge);

        return coDirectional && perpGap <= perpMax && alongGap <= alongMax;
    }

    internal static DimLine MergeMidline(DimLine left, DimLine right)
    {
        DimLine frame = right.Length > left.Length ? right : left;
        DimLine merged = MergePair(left, right, applyMinimumOffset: false);
        return merged with
        {
            WallGapMm = Math.Min(left.WallGapMm, right.WallGapMm),
            OutwardNormal = frame.OutwardNormal,
        };
    }

    private static DimLine MergePair(DimLine left, DimLine right, bool applyMinimumOffset)
    {
        DimLine frame = left;
        DimLine item = right;

        if (right.Length > left.Length)
        {
            frame = right;
            item = left;
        }

        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = item.ProjectInto(frame);

        double frameWeight = Math.Max(frame.MaterialLength, 1e-9);
        double alignedLength = item.MaterialLength * Math.Abs(item.Direction.DotProduct(frame.Direction));
        double itemWeight = Math.Max(alignedLength, 1e-9);
        double weightedPerp = (frame.PerpOffset * frameWeight) + (itemPerpOffset * itemWeight);
        double perpOffset = weightedPerp / (frameWeight + itemWeight);
        if (applyMinimumOffset)
        {
            perpOffset = RaiseToMinimumOffset(perpOffset, frame, frame.Perpendicular);
            perpOffset = RaiseToMinimumOffset(perpOffset, item, frame.Perpendicular);
        }

        var segments = new List<RoomBoundarySegment>(frame.Segments.Count + item.Segments.Count);
        segments.AddRange(frame.Segments);
        segments.AddRange(item.Segments);

        return new DimLine(
            frame.Direction,
            frame.Perpendicular,
            Math.Min(frame.AlongMin, itemAlongMin),
            Math.Max(frame.AlongMax, itemAlongMax),
            perpOffset,
            segments)
        {
            TraceId = DimLineJournal.NextId(),
            TraceFrom = [frame.TraceId, item.TraceId],
            AdoptedBoundaryElementIds = DimLine.UnionAdoptedBoundaryElementIds([frame, item]),
        };
    }

    private static double RaiseToMinimumOffset(double averagedPerpOffset, DimLine line, XYZ framePerpendicular)
    {
        double resolved = averagedPerpOffset;

        foreach (RoomBoundarySegment segment in line.Segments)
        {
            XYZ boundaryMidpoint = segment.Segment.Evaluate(0.5, true);
            double boundaryPerpOffset = boundaryMidpoint.DotProduct(framePerpendicular);
            double isoperimetricAreaM2 = UnitManager.FootSqToMeterSq(segment.Room.IsoperimetricAreaFtSq);
            double standardOffsetMm = DimensionThresholds.ResolveRoomOffsetMm(
                isoperimetricAreaM2,
                line.Perpendicular.X,
                line.Perpendicular.Y);
            double halfOffsetFt = UnitManager.MmToFoot(standardOffsetMm) / 2.0;
            double raised = boundaryPerpOffset + halfOffsetFt;
            resolved = Math.Max(resolved, raised);
        }

        return resolved;
    }
}

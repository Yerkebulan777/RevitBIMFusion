using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineMerger
{
    private static readonly double _invisibleMergePerpFt = UnitManager.MmToFoot(DimensionThresholds.InvisibleMergePerpMm);
    private static readonly double _mergeEnvelopeFt = UnitManager.MmToFoot(
        Math.Max(DimensionThresholds.HoleCollinearMergeGap, DimensionThresholds.MergePerpGapCeilingMm));

    private static double ResolveCollinearGapFt(RoomLine left, RoomLine right)
    {
        if (left.Weight != BoundaryWeight.RoomHole && right.Weight != BoundaryWeight.RoomHole)
        {
            return UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
        }

        // Δcollinear-порог пары с RoomHole = 3000 мм
        return UnitManager.MmToFoot(DimensionThresholds.HoleCollinearMergeGap);
    }

    // Δperp-порог пары — по средней длине двух линий: ступени ResolveMergePerpGapMm
    // (L ≤ 3 м → 300, ≤ 5 м → 500, иначе 1000). InvisibleMergePerpMm — пара с Invisible (шаг 2).
    private static double ResolvePerpGapFt(RoomLine left, RoomLine right)
    {
        double averageLength = (Length(left) + Length(right)) / 2.0;
        double averageLengthMm = UnitManager.FootToMm(averageLength);
        double perpGapMm = DimensionThresholds.ResolveMergePerpGapMm(averageLengthMm);
        return UnitManager.MmToFoot(perpGapMm);
    }

    public static List<RoomLine> MergeInsideRoom(IReadOnlyList<RoomLine> roomLines)
    {
        if (!IsSmallRoom(roomLines))
        {
            return MergeCore(roomLines, applyMinimumOffset: false);
        }

        (List<RoomLine> visibleLines, List<RoomLine> invisibleLines) = SeparateInvisible(roomLines);
        List<RoomLine> localMerged = MergeCore(visibleLines, applyMinimumOffset: false);
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    // Invisible до стадии 07; склейка с Insulation (enum 0) первыми.
    public static List<RoomLine> Merge(IReadOnlyList<RoomLine> rawLines)
    {
        (List<RoomLine> visibleLines, List<RoomLine> invisibleLines) = SeparateInvisible(rawLines);
        visibleLines.Sort((left, right) => left.Weight.CompareTo(right.Weight));
        List<RoomLine> merged = MergeCore(visibleLines, applyMinimumOffset: true);
        merged.AddRange(invisibleLines);
        return merged;
    }

    private static List<RoomLine> MergeCore(IReadOnlyList<RoomLine> rawLines, bool applyMinimumOffset)
    {
        var lines = new List<RoomLine>(rawLines);
        int count = lines.Count;
        if (count == 0)
        {
            return lines;
        }

        var alive = new bool[count];
        for (int i = 0; i < count; i++)
        {
            alive[i] = true;
        }

        var near = new List<int>();
        bool mergedAny = true;
        while (mergedAny)
        {
            mergedAny = false;
            PlanXyIndex index = BuildEnvelopeIndex(lines, alive);
            for (int idx = 0; idx < count; idx++)
            {
                if (!alive[idx])
                {
                    continue;
                }

                int last = idx;
                while (TryTake(index, idx, last, out int other))
                {
                    lines[idx] = MergePair(lines[idx], lines[other], applyMinimumOffset);
                    alive[other] = false;
                    mergedAny = true;
                    last = other;
                }
            }
        }

        var merged = new List<RoomLine>(count);
        for (int i = 0; i < count; i++)
        {
            if (alive[i])
            {
                merged.Add(lines[i]);
            }
        }

        return merged;

        // Кандидаты в порядке индекса: после склейки смотрим только other > last.
        bool TryTake(PlanXyIndex index, int idx, int last, out int other)
        {
            near.Clear();
            index.Visit(Envelope(lines[idx]), candidate =>
            {
                if (candidate > idx && alive[candidate])
                {
                    near.Add(candidate);
                }
            });
            near.Sort();
            for (int i = 0; i < near.Count; i++)
            {
                int candidate = near[i];
                if (candidate > last && alive[candidate] && IsMergePair(lines[idx], lines[candidate]))
                {
                    other = candidate;
                    return true;
                }
            }

            other = 0;
            return false;
        }
    }

    private static PlanXyIndex BuildEnvelopeIndex(List<RoomLine> lines, bool[] alive)
    {
        var index = new PlanXyIndex(_mergeEnvelopeFt);
        for (int i = 0; i < lines.Count; i++)
        {
            if (alive[i])
            {
                index.Add(i, Envelope(lines[i]));
            }
        }

        return index;
    }

    private static XyBox Envelope(RoomLine line)
    {
        var span = new RoomLineCornerJoin.AxisSpan(
            line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);
        return RoomLineCornerJoin.PaddedEnvelope(span, _mergeEnvelopeFt);
    }

    private static bool IsSmallRoom(IReadOnlyList<RoomLine> lines) =>
        lines.Count > 0
        && UnitManager.FootSqToMeterSq(lines[0].Dominant.Room.AreaFtSq) < DimensionThresholds.SmallRoomAreaM2;

    private static (List<RoomLine> Visible, List<RoomLine> Invisible) SeparateInvisible(IReadOnlyList<RoomLine> lines)
    {
        var visible = new List<RoomLine>(lines.Count);
        var invisible = new List<RoomLine>();

        foreach (RoomLine line in lines)
        {
            if (IsEntirelyInvisible(line))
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

    // Вес линии — min по сегментам; Invisible самый низкий приоритет, значит все грани Invisible.
    // Видимость на виде уже свёрнута в вес на шаге 2.5a (Resolve), повторно не проверяется.
    private static bool IsEntirelyInvisible(RoomLine line) => line.Weight == BoundaryWeight.Invisible;

    // Допуск пары: параллельность и сонаправленные нормали (IsAlmostEqualTo 1e-9), Δperp по средней длине,
    // along-gap. Пороги: ResolveCollinearGapFt (×3 с RoomHole) / ResolvePerpGapFt по средней
    // длине; пара с Invisible — InvisibleMergePerpMm и 1 % от along-gap (шаг 2).
    private static bool IsMergePair(RoomLine left, RoomLine right)
    {
        RoomLine frame = left;
        RoomLine item = right;

        if (Length(right) > Length(left))
        {
            frame = right;
            item = left;
        }

        if (!VectorHelper.IsParallel(frame.Direction, item.Direction))
        {
            return false;
        }

        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = SegmentMergePredicate.ProjectInto(
            frame.Direction,
            frame.Perpendicular,
            item.Direction,
            item.Perpendicular,
            item.AlongMin,
            item.AlongMax,
            item.PerpOffset);

        double perpGap = Math.Abs(frame.PerpOffset - itemPerpOffset);
        double itemOvershoot = itemAlongMin - frame.AlongMax;
        double frameOvershoot = frame.AlongMin - itemAlongMax;
        double alongGap = Math.Max(0, Math.Max(itemOvershoot, frameOvershoot));

        bool coDirectional = VectorHelper.AreCoDirectional(frame.Perpendicular, item.Perpendicular);
        bool invisible = IsEntirelyInvisible(left) || IsEntirelyInvisible(right);
        double alongGapFactor = invisible ? DimensionThresholds.InvisibleMergeAlongGapFactor : 1;
        double alongMax = ResolveCollinearGapFt(left, right) * alongGapFactor;
        double perpMax = invisible ? _invisibleMergePerpFt : ResolvePerpGapFt(left, right);

        return coDirectional && perpGap <= perpMax && alongGap <= alongMax;
    }

    private static RoomLine MergePair(RoomLine left, RoomLine right, bool applyMinimumOffset)
    {
        RoomLine frame = left;
        RoomLine item = right;

        if (Length(right) > Length(left))
        {
            frame = right;
            item = left;
        }

        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = SegmentMergePredicate.ProjectInto(
            frame.Direction,
            frame.Perpendicular,
            item.Direction,
            item.Perpendicular,
            item.AlongMin,
            item.AlongMax,
            item.PerpOffset);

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

        return new RoomLine(
            frame.Direction,
            frame.Perpendicular,
            Math.Min(frame.AlongMin, itemAlongMin),
            Math.Max(frame.AlongMax, itemAlongMax),
            perpOffset,
            segments);
    }

    private static double RaiseToMinimumOffset(double averagedPerpOffset, RoomLine line, XYZ framePerpendicular)
    {
        double resolved = averagedPerpOffset;

        foreach (RoomBoundarySegment segment in line.Segments)
        {
            XYZ boundaryMidpoint = segment.Segment.Evaluate(0.5, true);
            double boundaryPerpOffset = boundaryMidpoint.DotProduct(framePerpendicular);
            double roomAreaM2 = UnitManager.FootSqToMeterSq(segment.Room.AreaFtSq);
            double boundaryLengthMm = UnitManager.FootToWholeMm(segment.Segment.ApproximateLength);
            double standardOffsetMm = DimensionThresholds.ResolveRoomOffsetMm(
                roomAreaM2,
                boundaryLengthMm,
                line.Perpendicular.X,
                line.Perpendicular.Y);
            double halfOffsetFt = UnitManager.MmToFoot(standardOffsetMm) / 2.0;
            double raised = boundaryPerpOffset + halfOffsetFt;
            resolved = Math.Max(resolved, raised);
        }

        return resolved;
    }

    private static double Length(RoomLine line) => line.AlongMax - line.AlongMin;
}

using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineMerger
{
    // Индекс покрывает самый широкий Δperp, иначе такая пара не попадёт в кандидаты.
    private static double MergeEnvelopeFt => UnitManager.MmToFoot(Math.Max(
        DimensionThresholds.HoleCollinearMergeGap,
        DimensionThresholds.MaxMergePerpMm));

    internal static double ResolveCollinearGapFt(DimLine left, DimLine right)
    {
        if (left.Weight != BoundaryWeight.RoomHole && right.Weight != BoundaryWeight.RoomHole)
        {
            return UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
        }

        return UnitManager.MmToFoot(DimensionThresholds.HoleCollinearMergeGap);
    }

    public static List<DimLine> MergeInsideRoom(IReadOnlyList<DimLine> roomLines)
    {
        (List<DimLine> visibleLines, List<DimLine> invisibleLines) = SeparateInvisible(roomLines);
        List<DimLine> localMerged = MergeGreedy(visibleLines, MergeEnvelopeFt, IsMergePair, MergeAveraged);
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    // Invisible в склейку не входят и возвращаются как были.
    // Ось склейки — самая дальняя по нормали; пара склеивается, только если WallGapMm новой оси ≥ MergeMinWallGapMm.
    public static List<DimLine> Merge(IReadOnlyList<DimLine> rawLines, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        (List<DimLine> visibleLines, List<DimLine> invisibleLines) = SeparateInvisible(rawLines);
        visibleLines.Sort((left, right) => left.Weight.CompareTo(right.Weight));
        List<DimLine> merged = MergeGreedy(
            visibleLines,
            MergeEnvelopeFt,
            (left, right) => IsMergePair(left, right) && HasMergeWallGap(CrossSpan(left, right), walls),
            MergeCross);
        merged = RoomBoundaryFilter.MergeNested(merged);
        merged.AddRange(invisibleLines);
        for (int index = 0; index < merged.Count; index++)
        {
            merged[index] = RoomHolePairResolver.Measure(merged[index], walls);
        }

        return merged;
    }

    internal static bool HasMergeWallGap(RoomLineCornerJoin.AxisSpan span, IReadOnlyList<RoomHoleGridReach.Axis> walls)
        => RoomHoleGridReach.AxisGapMm(span, walls) >= DimensionThresholds.MergeMinWallGapMm;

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


    private static bool IsMergePair(DimLine left, DimLine right)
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
        double alongMax = ResolveCollinearGapFt(left, right);
        double perpMax = UnitManager.MmToFoot(BoundaryWeightExtensions.MergePerpGapMm(left.Weight, right.Weight));

        return VectorHelper.AreCoDirectional(frame.Perpendicular, item.Perpendicular)
            && SegmentMergePredicate.WithinPerpGap(frame.PerpOffset, itemPerpOffset, perpMax)
            && SegmentMergePredicate.AlongConnected(frame.AlongMin, frame.AlongMax, itemAlongMin, itemAlongMax, alongMax);
    }

    // Ось рамы (более длинной), PerpOffset — самый дальний из пары по её нормали.
    internal static RoomLineCornerJoin.AxisSpan FarthestSpan(DimLine left, DimLine right)
    {
        (DimLine frame, DimLine item) = FrameOf(left, right);
        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = item.ProjectInto(frame);
        return new RoomLineCornerJoin.AxisSpan(
            frame.Direction,
            frame.Perpendicular,
            Math.Min(frame.AlongMin, itemAlongMin),
            Math.Max(frame.AlongMax, itemAlongMax),
            Math.Max(frame.PerpOffset, itemPerpOffset));
    }

    internal static DimLine MergeFarthest(DimLine left, DimLine right) => Build(left, right, FarthestSpan(left, right));

    // Слияние: самая дальняя по нормали, но не ближе половины штатного отступа к исходным граням
    // (линия, не прошедшая Сдвиг, если шаг выключен).
    private static RoomLineCornerJoin.AxisSpan CrossSpan(DimLine left, DimLine right)
    {
        (DimLine frame, DimLine item) = FrameOf(left, right);
        RoomLineCornerJoin.AxisSpan span = FarthestSpan(left, right);
        double perpOffset = RaiseToMinimumOffset(span.PerpOffset, frame, frame.Perpendicular);
        perpOffset = RaiseToMinimumOffset(perpOffset, item, frame.Perpendicular);
        return span with { PerpOffset = perpOffset };
    }

    private static DimLine MergeCross(DimLine left, DimLine right) => Build(left, right, CrossSpan(left, right));

    private static (DimLine Frame, DimLine Item) FrameOf(DimLine left, DimLine right)
        => right.Length > left.Length ? (right, left) : (left, right);

    // Склейка внутри помещения: ось — среднее по длине отделки.
    private static DimLine MergeAveraged(DimLine left, DimLine right)
    {
        (DimLine frame, DimLine item) = FrameOf(left, right);
        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = item.ProjectInto(frame);

        double frameWeight = AxisWeight(frame, frame.MaterialLength);
        double alignedLength = item.MaterialLength * Math.Abs(item.Direction.DotProduct(frame.Direction));
        double itemWeight = AxisWeight(item, alignedLength);
        double weightedPerp = (frame.PerpOffset * frameWeight) + (itemPerpOffset * itemWeight);
        double perpOffset = weightedPerp / (frameWeight + itemWeight);

        return Build(left, right, new RoomLineCornerJoin.AxisSpan(
            frame.Direction,
            frame.Perpendicular,
            Math.Min(frame.AlongMin, itemAlongMin),
            Math.Max(frame.AlongMax, itemAlongMax),
            perpOffset));
    }

    private static DimLine Build(DimLine left, DimLine right, RoomLineCornerJoin.AxisSpan span)
    {
        (DimLine frame, DimLine item) = FrameOf(left, right);
        (double alongMin, double alongMax, double perpOffset) = (span.AlongMin, span.AlongMax, span.PerpOffset);
        var segments = new List<RoomBoundarySegment>(frame.Segments.Count + item.Segments.Count);
        segments.AddRange(frame.Segments);
        segments.AddRange(item.Segments);
        DimLine[] pair = [frame, item];
        return new DimLine(frame.Direction, frame.Perpendicular, alongMin, alongMax, perpOffset, segments)
        {
            PerimeterWeight = pair.Min(static line => line.Weight),
            DimensionElementIds = DimLine.UnionDimensionElementIds(pair),
            Geometry = segments.Count == 0 ? frame.RebuildGeometry(alongMin, alongMax, perpOffset) : null,
            TraceId = DimLineJournal.NextId(),
            TraceFrom = [frame.TraceId, item.TraceId],
            AdoptedBoundaryElementIds = DimLine.UnionAdoptedAndDimensionIds(pair),
        };
    }

    // У периметра нет длины отделки: в среднее оси входит его собственная длина.
    private static double AxisWeight(DimLine line, double materialLength)
        => Math.Max(line.IsPerimeter ? line.Length : materialLength, 1e-9);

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

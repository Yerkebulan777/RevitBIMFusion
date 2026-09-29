using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineMerger
{
    // Слияние: пара одного помещения или пара периметра склеивается при Δperp вдвое шире итогового порога.
    private const double SameRoomPerpFactor = 2.0;

    // Индекс покрывает самый широкий Δperp, иначе такая пара не попадёт в кандидаты.
    private static double MergeEnvelopeFt => UnitManager.MmToFoot(Math.Max(
        DimensionThresholds.CollinearGapMm,
        DimensionThresholds.MergePerpMm * SameRoomPerpFactor));

    // Встречные: RoomHole продолжает прямую с зазором ×3.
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
        // Индекс по порогу пары. MergeEnvelopeFt шире и тащит кандидатов, которые предикат всё равно отвергнет.
        List<DimLine> localMerged = MergeGreedy(
            visibleLines,
            UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm),
            TryMergeInside);
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    // Invisible в склейку не входят и возвращаются как были.
    // Ось склейки — самая дальняя по нормали; пара склеивается, только если WallGapMm новой оси ≥ MergeMinWallGapMm.
    public static List<DimLine> Merge(IReadOnlyList<DimLine> rawLines, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        (List<DimLine> visibleLines, List<DimLine> invisibleLines) = SeparateInvisible(rawLines);
        visibleLines.Sort((left, right) => left.Weight.CompareTo(right.Weight));
        List<DimLine> merged = MergeGreedy(visibleLines, MergeEnvelopeFt, (left, right) => TryMergeCross(left, right, walls));
        merged = RoomBoundaryFilter.MergeNested(merged);
        merged.AddRange(invisibleLines);
        for (int index = 0; index < merged.Count; index++)
        {
            merged[index] = RoomHolePairResolver.Measure(merged[index], walls);
        }

        return merged;
    }

    // Жадная склейка до неподвижной точки: линия idx поглощает кандидатов по возрастанию индекса,
    // после склейки смотрим только other > last. Кандидаты — из индекса конвертов с запасом padFt.
    // tryMerge: null — пара не склеивается.
    internal static List<DimLine> MergeGreedy(
        IReadOnlyList<DimLine> rawLines,
        double padFt,
        Func<DimLine, DimLine, DimLine?> tryMerge)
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
                while (Take(index, idx, last, out int other) is DimLine merged)
                {
                    lines[idx] = merged;
                    alive[other] = false;
                    mergedAny = true;
                    last = other;
                }
            }
        }

        return [.. lines.Where((_, i) => alive[i])];

        DimLine? Take(PlanXyIndex index, int idx, int last, out int other)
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
                if (candidate > last && alive[candidate] && tryMerge(lines[idx], lines[candidate]) is DimLine result)
                {
                    other = candidate;
                    return result;
                }
            }

            other = 0;
            return null;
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


    // Пара в раме более длинной: item спроецирована в её базис. Охват вдоль — от крайней до крайней.
    internal readonly record struct MergeFrame(DimLine Frame, DimLine Item, double ItemAlongMin, double ItemAlongMax, double ItemPerpOffset)
    {
        public double AlongMin => Math.Min(Frame.AlongMin, ItemAlongMin);
        public double AlongMax => Math.Max(Frame.AlongMax, ItemAlongMax);
        public double FarthestPerpOffset => Math.Max(Frame.PerpOffset, ItemPerpOffset);

        public RoomLineCornerJoin.AxisSpan SpanAt(double perpOffset)
            => new(Frame.Direction, Frame.Perpendicular, AlongMin, AlongMax, perpOffset);

        public static MergeFrame Of(DimLine left, DimLine right)
        {
            (DimLine frame, DimLine item) = right.Length > left.Length ? (right, left) : (left, right);
            (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = item.ProjectInto(frame);
            return new MergeFrame(frame, item, itemAlongMin, itemAlongMax, itemPerpOffset);
        }
    }

    private static bool IsMergePair(MergeFrame pair, double perpFactor)
    {
        DimLine frame = pair.Frame;
        DimLine item = pair.Item;
        if (!VectorHelper.IsParallel(frame.Direction, item.Direction))
        {
            return false;
        }

        // Пороги общие с 04 Продление, вес не влияет.
        double alongMax = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
        double perpMax = perpFactor * UnitManager.MmToFoot(DimensionThresholds.MergePerpMm);

        return VectorHelper.AreCoDirectional(frame.Perpendicular, item.Perpendicular)
            && IsSameKindPair(frame, item, Math.Abs(frame.PerpOffset - pair.ItemPerpOffset), perpFactor)
            && SegmentMergePredicate.WithinPerpGap(frame.PerpOffset, pair.ItemPerpOffset, perpMax)
            && SegmentMergePredicate.AlongConnected(frame.AlongMin, frame.AlongMax, pair.ItemAlongMin, pair.ItemAlongMax, alongMax);
    }

    // Периметр не смешивается с комнатами и склеивается только на одной прямой: уступ фасада — своя цепочка.
    internal static bool IsSameKindPair(DimLine left, DimLine right, double perpGapFt, double perpFactor = 1.0)
        => left.IsPerimeter == right.IsPerimeter
            && (!left.IsPerimeter || UnitManager.FootToWholeMm(perpGapFt) <= DimensionThresholds.PerimeterMergePerpMm * perpFactor);

    // Одно помещение — по доминирующему сегменту, как у пар отверстий. У периметра помещений нет: пара периметра тоже «одно».
    private static bool IsSameRoom(DimLine left, DimLine right)
        => left.IsPerimeter || right.IsPerimeter
            ? left.IsPerimeter && right.IsPerimeter
            : left.Dominant.Room.Id == right.Dominant.Room.Id;

    private static DimLine? TryMergeInside(DimLine left, DimLine right)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        DimLine frame = pair.Frame;
        double gapFt = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
        if (!VectorHelper.IsParallel(frame.Direction, pair.Item.Direction)
            || !VectorHelper.AreCoDirectional(frame.Perpendicular, pair.Item.Perpendicular)
            || !SegmentMergePredicate.WithinPerpGap(frame.PerpOffset, pair.ItemPerpOffset, gapFt)
            || !SegmentMergePredicate.AlongConnected(
                frame.AlongMin, frame.AlongMax, pair.ItemAlongMin, pair.ItemAlongMax, gapFt))
        {
            return null;
        }

        return Build(pair, (frame.PerpOffset + pair.ItemPerpOffset) / 2.0);
    }

    // Слияние: ось — самая дальняя по нормали, но не ближе половины штатного отступа к исходным граням
    // (линия, не прошедшая Сдвиг, если шаг выключен).
    private static DimLine? TryMergeCross(DimLine left, DimLine right, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        if (!IsMergePair(pair, IsSameRoom(left, right) ? SameRoomPerpFactor : 1.0))
        {
            return null;
        }

        double perpOffset = RaiseToMinimumOffset(pair.FarthestPerpOffset, pair.Frame, pair.Frame.Perpendicular);
        perpOffset = RaiseToMinimumOffset(perpOffset, pair.Item, pair.Frame.Perpendicular);
        return TryBuildAwayFromWall(pair, perpOffset, walls);
    }

    // Встречные продолжения: ось — самая дальняя по нормали рамы. Предикат пары — у вызывающего.
    internal static DimLine? TryMergeFarthest(MergeFrame pair, IReadOnlyList<RoomHoleGridReach.Axis> walls)
        => TryBuildAwayFromWall(pair, pair.FarthestPerpOffset, walls);

    // Пара склеивается, только если WallGapMm новой оси ≥ MergeMinWallGapMm; замер переходит на линию.
    private static DimLine? TryBuildAwayFromWall(MergeFrame pair, double perpOffset, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        int wallGapMm = RoomHoleGridReach.AxisGapMm(pair.SpanAt(perpOffset), walls);
        return wallGapMm < DimensionThresholds.MergeMinWallGapMm
            ? null
            : Build(pair, perpOffset) with { WallGapMm = wallGapMm };
    }

    private static DimLine Build(MergeFrame pair, double perpOffset)
    {
        DimLine frame = pair.Frame;
        DimLine item = pair.Item;
        double alongMin = pair.AlongMin;
        double alongMax = pair.AlongMax;
        var segments = new List<RoomBoundarySegment>(frame.Segments.Count + item.Segments.Count);
        segments.AddRange(frame.Segments);
        segments.AddRange(item.Segments);
        DimLine[] lines = [frame, item];
        return new DimLine(frame.Direction, frame.Perpendicular, alongMin, alongMax, perpOffset, segments)
        {
            Weight = lines.Min(static line => line.Weight),
            DimensionElementIds = DimLine.UnionDimensionElementIds(lines),
            Geometry = segments.Count == 0 ? frame.RebuildGeometry(alongMin, alongMax, perpOffset) : null,
            TraceId = DimLineJournal.NextId(),
            TraceFrom = [frame.TraceId, item.TraceId],
            AdoptedBoundaryElementIds = DimLine.UnionAdoptedAndDimensionIds(lines),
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

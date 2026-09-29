using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineMerger
{
    // Индекс покрывает и зазор вдоль, и самый широкий Δperp, иначе такая пара не попадёт в кандидаты.
    private static double MergeEnvelopeFt => UnitManager.MmToFoot(Math.Max(
        DimensionThresholds.CollinearGapMm,
        DimensionThresholds.MaxMergePerpMm));

    public static List<DimLine> MergeInsideRoom(IReadOnlyList<DimLine> roomLines)
    {
        (List<DimLine> visibleLines, List<DimLine> invisibleLines) = SeparateInvisible(roomLines);
        // Индекс по порогу пары 05.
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

        // Item в базисе рамы: у встречных (09) её собственная нормаль смотрит назад.
        public RoomLineCornerJoin.AxisSpan ItemSpan
            => new(Frame.Direction, Frame.Perpendicular, ItemAlongMin, ItemAlongMax, ItemPerpOffset);

        // Параллельны, нормали в одну сторону, |Δperp| ≤ perpMaxFt. Общая проверка 05 и 09; вдоль — у вызывающего.
        public bool IsCoaxial(double perpMaxFt)
            => VectorHelper.IsParallel(Frame.Direction, Item.Direction)
                && VectorHelper.AreCoDirectional(Frame.Perpendicular, Item.Perpendicular)
                && SegmentMergePredicate.WithinPerpGap(Frame.PerpOffset, ItemPerpOffset, perpMaxFt);

        public bool AlongConnected(double gapFt)
            => SegmentMergePredicate.AlongConnected(Frame.AlongMin, Frame.AlongMax, ItemAlongMin, ItemAlongMax, gapFt);

        public static MergeFrame Of(DimLine left, DimLine right)
        {
            (DimLine frame, DimLine item) = right.Length > left.Length ? (right, left) : (left, right);
            (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = item.ProjectInto(frame);
            return new MergeFrame(frame, item, itemAlongMin, itemAlongMax, itemPerpOffset);
        }
    }

    // 08 Слияние: Δperp по весу (разный вес — среднее). Одно помещение — плюс SameRoomMergePerpExtraMm.
    // Вдоль — перекрытие (зазор < 0) или зазор ≤ CollinearGapMm, вес не влияет.
    // Нормали в одну сторону проверяет IsCoaxial.
    private static bool IsMergePair(MergeFrame pair)
    {
        double perpMm = BoundaryWeightExtensions.MergePerpGapMm(pair.Frame.Weight, pair.Item.Weight);
        if (SharesRoom(pair.Frame, pair.Item))
        {
            perpMm += DimensionThresholds.SameRoomMergePerpExtraMm;
        }

        return pair.IsCoaxial(UnitManager.MmToFoot(perpMm))
            && pair.AlongConnected(UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm));
    }

    // Общее помещение — пересечение Rooms. Обе без помещения добавку не получают.
    private static bool SharesRoom(DimLine left, DimLine right)
    {
        IReadOnlyList<RoomRef> leftRooms = left.Rooms;
        IReadOnlyList<RoomRef> rightRooms = right.Rooms;
        foreach (RoomRef room in leftRooms)
        {
            foreach (RoomRef other in rightRooms)
            {
                if (room.Id == other.Id)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // 05 Склейка: |Δperp| и зазор вдоль ≤ CollinearGapMm, ось — середина PerpOffset.
    private static DimLine? TryMergeInside(DimLine left, DimLine right)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        double gapFt = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
        return pair.IsCoaxial(gapFt) && pair.AlongConnected(gapFt)
            ? Build(pair, (pair.Frame.PerpOffset + pair.ItemPerpOffset) / 2.0)
            : null;
    }

    // Слияние: ось — самая дальняя по нормали, но не ближе половины штатного отступа к исходным граням
    // (линия, не прошедшая Сдвиг, если шаг выключен).
    private static DimLine? TryMergeCross(DimLine left, DimLine right, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        if (!IsMergePair(pair))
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
    // Луч WallGapMm видит лишь стены впереди, поэтому ось ещё и не перескакивает стену перед исходной линией.
    private static DimLine? TryBuildAwayFromWall(MergeFrame pair, double perpOffset, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        int wallGapMm = RoomHoleGridReach.AxisGapMm(pair.SpanAt(perpOffset), walls);
        return wallGapMm < DimensionThresholds.MergeMinWallGapMm
            || !StaysBeforeWall(pair.Frame.Span, perpOffset - pair.Frame.PerpOffset, walls)
            || !StaysBeforeWall(pair.ItemSpan, perpOffset - pair.ItemPerpOffset, walls)
            ? null
            : Build(pair, perpOffset) with { WallGapMm = wallGapMm };
    }

    // Зазор меряется заново: WallGapMm до сдвига — 0, а шаги 07–09 переставляются.
    private static bool StaysBeforeWall(
        RoomLineCornerJoin.AxisSpan span, double shiftFt, IReadOnlyList<RoomHoleGridReach.Axis> walls)
        => ShiftAllowed(shiftFt, RoomHoleGridReach.AxisGapMm(span, walls), DimensionThresholds.MergeMinWallGapMm);

    // Ось не перескакивает стену перед линией: сдвиг ≤ WallGapMm линии − marginMm. Общее правило 08–10.
    internal static bool ShiftAllowed(double shiftFt, int wallGapMm, double marginMm)
        => UnitManager.FootToWholeMm(shiftFt) <= wallGapMm - marginMm;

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
            Weight = frame.Weight.Combine(item.Weight),
            DimensionElementIds = DimLine.UnionDimensionElementIds(lines),
            Geometry = segments.Count == 0 ? frame.RebuildGeometry(alongMin, alongMax, perpOffset) : null,
            TraceId = DimLineJournal.NextId(frame.TraceId, item.TraceId),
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

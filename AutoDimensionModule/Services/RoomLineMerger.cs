using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineMerger
{
    // Иначе пара с широким Δperp или along-gap не попадёт в кандидаты.
    private static double MergeEnvelopeFt => UnitManager.MmToFoot(Math.Max(
        DimensionThresholds.CollinearGapMm,
        DimensionThresholds.MaxMergePerpMm));

    public static List<DimLine> MergeInsideRoom(IReadOnlyList<DimLine> roomLines, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        (List<DimLine> visibleLines, List<DimLine> invisibleLines) = SeparateInvisible(Stamp(roomLines, walls));
        List<DimLine> localMerged = MergeGreedy(
            visibleLines,
            UnitManager.MmToFoot(DimensionThresholds.ContourCollinearPerpMm),
            (left, right) => TryMergeInside(left, right, walls));
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    // Ось — самая дальняя вдоль нормали сдвига, если WallGapMm новой оси ≥ MergeMinWallGapMm.
    public static List<DimLine> Merge(IReadOnlyList<DimLine> rawLines, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        (List<DimLine> visibleLines, List<DimLine> invisibleLines) = SeparateInvisible(Stamp(rawLines, walls));
        visibleLines.Sort((left, right) => left.Weight.CompareTo(right.Weight));
        List<DimLine> merged = MergeGreedy(visibleLines, MergeEnvelopeFt, (left, right) => TryMergeCross(left, right, walls));
        merged.AddRange(invisibleLines);
        for (int index = 0; index < merged.Count; index++)
        {
            merged[index] = merged[index] with { WallGapMm = RoomHoleGridReach.AxisGapMm(merged[index].Span, walls) };
        }

        return merged;
    }

    // До неподвижной точки: idx поглощает кандидатов с other > last. null — пара не склеивается.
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

    // Invisible — все грани Invisible.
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


    // Рама — более длинная. Охват вдоль — от крайней до крайней.
    internal readonly record struct MergeFrame(DimLine Frame, DimLine Item, double ItemAlongMin, double ItemAlongMax, double ItemPerpOffset)
    {
        public double AlongMin => Math.Min(Frame.AlongMin, ItemAlongMin);
        public double AlongMax => Math.Max(Frame.AlongMax, ItemAlongMax);
        public double FarthestPerpOffset => Math.Max(Frame.PerpOffset, ItemPerpOffset);
        public double MidPerpOffset => (Frame.PerpOffset + ItemPerpOffset) / 2.0;

        public RoomLineCornerJoin.AxisSpan SpanAt(double perpOffset)
            => new(Frame.Direction, Frame.ShiftNormal, AlongMin, AlongMax, perpOffset);

        // У встречных её нормаль сдвига смотрит назад: базис — рамы.
        public RoomLineCornerJoin.AxisSpan ItemSpan
            => new(Frame.Direction, Frame.ShiftNormal, ItemAlongMin, ItemAlongMax, ItemPerpOffset);

        // Параллельны, нормали сдвига в одну сторону, |Δperp| ≤ perpMaxFt. Вдоль проверяет вызывающий.
        public bool SameShiftWithin(double perpMaxFt) => AlignedWithin(perpMaxFt, sameDirection: true);

        // То же, нормали сдвига друг на друга.
        public bool OppositeShiftWithin(double perpMaxFt) => AlignedWithin(perpMaxFt, sameDirection: false);

        private bool AlignedWithin(double perpMaxFt, bool sameDirection)
        {
            double dot = Frame.ShiftNormal.DotProduct(Item.ShiftNormal);
            return VectorHelper.IsParallel(Frame.Direction, Item.Direction)
                && VectorHelper.IsParallel(Frame.ShiftNormal, Item.ShiftNormal)
                && (sameDirection ? dot > 0 : dot < 0)
                && SegmentMergePredicate.WithinPerpGap(Frame.PerpOffset, ItemPerpOffset, perpMaxFt);
        }

        public bool AlongConnected(double gapFt)
            => SegmentMergePredicate.AlongConnected(Frame.AlongMin, Frame.AlongMax, ItemAlongMin, ItemAlongMax, gapFt);

        public static MergeFrame Of(DimLine left, DimLine right)
        {
            (DimLine frame, DimLine item) = right.Length > left.Length ? (right, left) : (left, right);
            (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = item.ProjectInto(frame);
            return new MergeFrame(frame, item, itemAlongMin, itemAlongMax, itemPerpOffset);
        }
    }

    // Δperp по весу (разный — среднее), одно помещение — плюс добавка. Вдоль вес не влияет.
    private static bool IsMergePair(MergeFrame pair)
    {
        double perpMm = BoundaryWeightExtensions.MergePerpGapMm(pair.Frame.Weight, pair.Item.Weight);
        if (SharesRoom(pair.Frame, pair.Item))
        {
            perpMm += DimensionThresholds.SameRoomMergePerpExtraMm;
        }

        return pair.SameShiftWithin(UnitManager.MmToFoot(perpMm))
            && pair.AlongConnected(UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm));
    }

    // Обе без помещения добавку не получают.
    internal static bool SharesRoom(DimLine left, DimLine right)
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

    // Ось — середина. Разрыв вдоль закрывает слияние попутных, не этот шаг.
    private static DimLine? TryMergeInside(DimLine left, DimLine right, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        double perpMm = BoundaryWeightExtensions.JoinPerpMm(
            DimensionThresholds.ContourCollinearPerpMm, left.Weight, right.Weight);
        return pair.SameShiftWithin(UnitManager.MmToFoot(perpMm)) && pair.AlongConnected(0)
            && KeepsParallelWall(pair, pair.MidPerpOffset)
            ? Build(pair, pair.SpanAt(pair.MidPerpOffset))
            : null;
    }

    private static DimLine? TryMergeCross(DimLine left, DimLine right, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        return IsMergePair(pair)
            ? TryBuildAwayFromWall(pair, pair.FarthestPerpOffset, walls, DimensionThresholds.MergeMinWallGapMm)
            : null;
    }

    // 09 и 11: длинная перекрывает короткую с допуском CollinearGapMm, |Δperp| ≤ perpMaxMm,
    // стены между не закрывают короткую. sameDirection — нормали в одну сторону, иначе друг на друга.
    internal static bool IsNestedSpan(
        MergeFrame pair,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        bool sameDirection,
        double perpMaxMm)
    {
        double perpMax = UnitManager.MmToFoot(perpMaxMm);
        if (!(sameDirection ? pair.SameShiftWithin(perpMax) : pair.OppositeShiftWithin(perpMax))
            || !RoomHoleGridReach.CoversShortLine(
                pair.Frame.AlongMin,
                pair.Frame.AlongMax,
                pair.ItemAlongMin,
                pair.ItemAlongMax,
                DimensionThresholds.CollinearGapMm))
        {
            return false;
        }

        bool sameLength = pair.Frame.Length == pair.Item.Length;
        (double frameAlongMin, double frameAlongMax, double framePerp) = sameLength
            ? pair.Frame.ProjectInto(pair.Item)
            : default;
        return !RoomHoleGridReach.BlocksNested(
            pair.Frame.Span, pair.ItemAlongMin, pair.ItemAlongMax, pair.ItemPerpOffset,
            pair.Item.Span, frameAlongMin, frameAlongMax, framePerp,
            sameLength, walls);
    }

    // Ось — середина. Сдвиг вперёд, который перескакивает стену, пару не берёт.
    internal static DimLine? TryMergeNested(DimLine left, DimLine right, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        double mid = pair.MidPerpOffset;
        double perpMm = BoundaryWeightExtensions.JoinPerpMm(
            DimensionThresholds.FilterPairMaxPerpMm, left.Weight, right.Weight);
        if (!IsNestedSpan(pair, walls, sameDirection: true, perpMm)
            || !KeepsParallelWall(pair, mid)
            || !ShiftAllowed(mid - pair.ItemPerpOffset, RoomHoleGridReach.AxisGapMm(pair.ItemSpan, walls), 0)
            || !ShiftAllowed(mid - pair.Frame.PerpOffset, RoomHoleGridReach.AxisGapMm(pair.Frame.Span, walls), 0))
        {
            return null;
        }

        DimLine built = Build(pair, pair.SpanAt(mid));
        return built with { WallGapMm = RoomHoleGridReach.AxisGapMm(built.Span, walls) };
    }

    // minGapMm: 08 — MergeMinWallGapMm (зазор новой оси и запас сдвига). null — зазор не проверяется (10).
    // Встречные нормали — нормаль сдвига в сторону большего WallGapMm, равенство — нормаль рамы.
    internal static DimLine? TryBuildAwayFromWall(
        MergeFrame pair, double perpOffset, IReadOnlyList<RoomHoleGridReach.Axis> walls, double? minGapMm)
    {
        if (!KeepsParallelWall(pair, perpOffset))
        {
            return null;
        }

        RoomLineCornerJoin.AxisSpan axis = pair.SpanAt(perpOffset);
        int wallGapMm = RoomHoleGridReach.AxisGapMm(axis, walls);
        if (pair.Item.ShiftOpposes(pair.Frame) && RoomHoleGridReach.AxisGapMm(axis.Reversed, walls) is int backGapMm && backGapMm > wallGapMm)
        {
            (axis, wallGapMm) = (axis.Reversed, backGapMm);
        }

        return minGapMm is double gap
            && (wallGapMm < gap
                || !StaysBeforeWall(pair.Frame.Span, perpOffset - pair.Frame.PerpOffset, walls, gap)
                || !StaysBeforeWall(pair.ItemSpan, perpOffset - pair.ItemPerpOffset, walls, gap))
            ? null
            : Build(pair, axis) with { WallGapMm = wallGapMm };
    }

    // До сдвига WallGapMm = 0, а шаги 08–12 переставляются — зазор меряется здесь. Луч — в сторону сдвига, вперёд или назад.
    private static bool StaysBeforeWall(
        RoomLineCornerJoin.AxisSpan span, double shiftFt, IReadOnlyList<RoomHoleGridReach.Axis> walls, double marginMm)
        => shiftFt >= 0
            ? ShiftAllowed(shiftFt, RoomHoleGridReach.AxisGapMm(span, walls), marginMm)
            : ShiftAllowed(-shiftFt, RoomHoleGridReach.AxisGapMm(span.Reversed, walls), marginMm);

    private static bool KeepsParallelWall(MergeFrame pair, double newPerp)
        => RoomHoleGridReach.WithinWallAxes(AxesIn(pair.Frame, pair.Frame.Direction, pair.Frame.ShiftNormal), newPerp)
            && RoomHoleGridReach.WithinWallAxes(AxesIn(pair.Item, pair.Frame.Direction, pair.Frame.ShiftNormal), newPerp);

    private static List<DimLine> Stamp(IReadOnlyList<DimLine> lines, IReadOnlyList<RoomHoleGridReach.Axis> walls)
        => [.. lines.Select(line => line.WithWallAxis(walls))];

    private static IReadOnlyList<double> AxesIn(DimLine line, XYZ direction, XYZ shiftNormal)
    {
        if (line.WallAxes is not { Count: > 0 })
        {
            return [];
        }

        double mid = (line.AlongMin + line.AlongMax) * 0.5;
        var axes = new List<double>(line.WallAxes.Count);
        foreach (double axis in line.WallAxes)
        {
            (_, _, double perp) = SegmentMergePredicate.ProjectInto(
                direction, shiftNormal, line.Direction, line.ShiftNormal, mid, mid, axis);
            if (!axes.Exists(have => Math.Abs(have - perp) < 1e-6))
            {
                axes.Add(perp);
            }
        }

        return axes;
    }

    // Сдвиг ≤ WallGapMm − marginMm. Вложение попутных и склейка с зазором до стены.
    internal static bool ShiftAllowed(double shiftFt, int wallGapMm, double marginMm)
        => UnitManager.FootToWholeMm(shiftFt) <= wallGapMm - marginMm;

    // Направление — биссектриса. Отрезок прежней оси переносится в этот базис, положение середины сохраняется.
    // target — новая ось в базисе рамы, нормаль сдвига берётся с её стороны.
    private static DimLine Build(MergeFrame pair, RoomLineCornerJoin.AxisSpan target)
    {
        DimLine frame = pair.Frame;
        DimLine item = pair.Item;
        XYZ direction = VectorHelper.MeanDirection(frame.Direction, item.Direction);
        XYZ shiftNormal = VectorHelper.ShiftToward(direction, target.ShiftNormal);
        (double alongMin, double alongMax, double perp) = SegmentMergePredicate.ProjectInto(
            direction,
            shiftNormal,
            target.Direction,
            target.ShiftNormal,
            target.AlongMin,
            target.AlongMax,
            target.PerpOffset);
        DimLine[] lines = [frame, item];
        DimLine weightSource = frame.Weight.Combine(item.Weight) == frame.Weight ? frame : item;
        IReadOnlyList<RoomRef> rooms = [.. frame.Rooms.Concat(item.Rooms).Distinct()];
        return new DimLine(direction, shiftNormal, alongMin, alongMax, perp, rooms)
        {
            Weight = weightSource.Weight,
            HostId = weightSource.HostId,
            WeightWhy = weightSource.WeightWhy,
            DimensionElementIds = DimLine.UnionDimensionElementIds(lines),
            WallAxes = [.. AxesIn(frame, direction, shiftNormal).Concat(AxesIn(item, direction, shiftNormal))],
            TraceId = DimLineJournal.NextId(frame.TraceId, item.TraceId),
            Chords = [.. frame.Chords, .. item.Chords],
            OwnBoundaryElementIds = [.. frame.OwnBoundaryElementIds.Union(item.OwnBoundaryElementIds)],
            Adopted = DimLine.UnionAdopted(lines),
        };
    }

}

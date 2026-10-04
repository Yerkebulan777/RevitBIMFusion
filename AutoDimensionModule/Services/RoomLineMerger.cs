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
        List<DimLine> localMerged = MergeFixedPoint(
            visibleLines,
            UnitManager.MmToFoot(DimensionThresholds.ContourCollinearPerpMm),
            (left, right) => TryMergeInside(left, right));
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    // 08: продолжение, вложение и слияние одним жадным проходом. Зазор и счёт — у всех видимых линий до прохода.
    // Очередь — по плотности граней, менее плотные первыми. Голова берёт соседа, чья склейка даёт больший DimLineScore;
    // склейка встаёт в конец очереди. Нет пары — линия остаётся, её ещё может взять другая.
    // Invisible и плотные (Critical) в проход не входят; плотная склейка дальше не склеивается.
    public static List<DimLine> Merge(
        IReadOnlyList<DimLine> rawLines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        DimensionReferenceCounter references)
    {
        (List<DimLine> visible, List<DimLine> invisible) = SeparateInvisible(Stamp(rawLines, walls));
        double padFt = MergeEnvelopeFt;
        List<DimLine> lines = [.. visible
            .Select(line => references.Scored(line.WithWallGap(walls)))
            .OrderBy(static line => line.Score!.Value.RefsPerMetre)];
        var alive = new List<bool>(lines.Count);
        var index = new PlanXyIndex(padFt);
        var queue = new Queue<int>();
        for (int i = 0; i < lines.Count; i++)
        {
            alive.Add(true);
            Enlist(i);
        }

        var near = new List<int>();
        while (queue.Count > 0)
        {
            int head = queue.Dequeue();
            if (!alive[head])
            {
                continue;
            }

            Near(index, Envelope(lines[head], padFt), candidate => candidate != head && alive[candidate], near);
            DimLine? best = null;
            double bestTotal = double.NegativeInfinity;
            bool bestMerge = false;
            int partner = -1;
            foreach (int candidate in near)
            {
                if (TryJoin(lines[head], lines[candidate], walls) is (DimLine joined, bool merge)
                    && references.Scored(joined) is DimLine scored
                    && scored.Score!.Value.Total > bestTotal)
                {
                    (best, bestTotal, bestMerge, partner) = (scored, scored.Score.Value.Total, merge, candidate);
                }
            }

            if (best is null)
            {
                continue;
            }

            best = best with { TraceId = DimLineJournal.NextId(lines[head].TraceId, lines[partner].TraceId) };
            DimLineJournal.Note(DimLineStyles.CrossMerge, "#" + lines[head].TraceId + "+#" + lines[partner].TraceId
                + "→#" + best.TraceId + (bestMerge ? " merge" : " join") + " score " + best.Score);
            alive[head] = false;
            alive[partner] = false;
            index.Remove(head);
            index.Remove(partner);
            lines.Add(best);
            alive.Add(true);
            Enlist(lines.Count - 1);
        }

        return [.. lines.Where((_, i) => alive[i]), .. invisible.Select(line => line.WithWallGap(walls))];

        void Enlist(int i)
        {
            if (!lines[i].Score!.Value.Critical)
            {
                index.Add(i, Envelope(lines[i], padFt));
                queue.Enqueue(i);
            }
        }
    }

    // 05: до неподвижной точки, idx поглощает кандидатов с other > last. null — пара не склеивается.
    private static List<DimLine> MergeFixedPoint(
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
                    lines[idx] = merged with { TraceId = DimLineJournal.NextId(lines[idx].TraceId, lines[other].TraceId) };
                    alive[other] = false;
                    mergedAny = true;
                    last = other;
                }
            }
        }

        return [.. lines.Where((_, i) => alive[i])];

        DimLine? Take(PlanXyIndex index, int idx, int last, out int other)
        {
            Near(index, Envelope(lines[idx], padFt), candidate => candidate > idx && alive[candidate], near);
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

    // Кандидаты в конверте по возрастанию номера.
    private static void Near(PlanXyIndex index, XyBox box, Func<int, bool> keep, List<int> into)
    {
        into.Clear();
        index.Visit(box, candidate =>
        {
            if (keep(candidate))
            {
                into.Add(candidate);
            }
        });
        into.Sort();
    }

    private static XyBox Envelope(DimLine line, double padFt) => RoomLineCornerJoin.PaddedEnvelope(line.Span, padFt);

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

        // Параллельны, |Δperp| ≤ perpMaxFt, нормали сдвига любые. Вдоль проверяет вызывающий.
        public bool ParallelWithin(double perpMaxFt)
            => VectorHelper.IsParallel(Frame.Direction, Item.Direction)
                && SegmentMergePredicate.WithinPerpGap(Frame.PerpOffset, ItemPerpOffset, perpMaxFt);

        // То же, нормали сдвига в одну сторону.
        public bool SameShiftWithin(double perpMaxFt) => ParallelWithin(perpMaxFt) && Frame.ShiftNormal.DotProduct(Item.ShiftNormal) > 0;

        // То же, нормали сдвига друг на друга.
        public bool OppositeShiftWithin(double perpMaxFt) => ParallelWithin(perpMaxFt) && Frame.ShiftNormal.DotProduct(Item.ShiftNormal) < 0;

        public bool AlongConnected(double gapFt)
            => SegmentMergePredicate.AlongConnected(Frame.AlongMin, Frame.AlongMax, ItemAlongMin, ItemAlongMax, gapFt);

        public static MergeFrame Of(DimLine left, DimLine right)
        {
            (DimLine frame, DimLine item) = right.Length > left.Length ? (right, left) : (left, right);
            (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = item.ProjectInto(frame);
            return new MergeFrame(frame, item, itemAlongMin, itemAlongMax, itemPerpOffset);
        }
    }

    // Δperp по весу (разный — среднее), одно помещение — плюс добавка. Вдоль вес не влияет. Нормали сдвига любые.
    private static bool IsMergePair(MergeFrame pair)
    {
        double perpMm = BoundaryWeightExtensions.MergePerpGapMm(pair.Frame.Weight, pair.Item.Weight);
        if (SharesRoom(pair.Frame, pair.Item))
        {
            perpMm += DimensionThresholds.SameRoomMergePerpExtraMm;
        }

        return pair.ParallelWithin(UnitManager.MmToFoot(perpMm))
            && pair.AlongConnected(UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm));
    }

    // Обе без помещения добавку не получают.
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

    // Ось — середина. Зазор между торцами — тот же допуск, что и |Δperp|.
    // Вес — меньший приоритет (большее значение). HostId и причина — у этой линии.
    private static DimLine? TryMergeInside(DimLine left, DimLine right)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        double collinearFt = UnitManager.MmToFoot(DimensionThresholds.ContourCollinearPerpMm);
        if (!pair.SameShiftWithin(collinearFt) || !pair.AlongConnected(collinearFt))
        {
            return null;
        }

        DimLine source = pair.Frame.Weight >= pair.Item.Weight ? pair.Frame : pair.Item;
        return Build(pair, pair.SpanAt(pair.MidPerpOffset)) with
        {
            Weight = source.Weight,
            HostId = source.HostId,
            WeightWhy = source.WeightWhy,
        };
    }

    // Пороги слияния попутных у всех вариантов: пара (IsMergePair), зазор новой оси и запас сдвига — MergeMinWallGapMm,
    // от оси стены — SameShiftWallAxisMm или OppositeShiftWallAxisMm. Вдоль, в базисе рамы: короткая внутри длинной с выступом торца ≤ CollinearGapMm — вложение,
    // стык без перекрытия — продолжение (обе — ось посередине); перекрытие с большим выступом — слияние (ось самая дальняя).
    // Вложенная за стенами остаётся. Merge — признак слияния для лога и оси.
    private static (DimLine Line, bool Merge)? TryJoin(DimLine left, DimLine right, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        if (!IsMergePair(pair))
        {
            return null;
        }

        bool nested = RoomHoleGridReach.CoversShortLine(
            pair.Frame.AlongMin, pair.Frame.AlongMax, pair.ItemAlongMin, pair.ItemAlongMax, DimensionThresholds.CollinearGapMm);
        if (nested && BehindWalls(pair, walls))
        {
            return null;
        }

        bool merge = !nested && pair.ItemAlongMax > pair.Frame.AlongMin && pair.ItemAlongMin < pair.Frame.AlongMax;
        double perp = merge ? pair.FarthestPerpOffset : pair.MidPerpOffset;
        return TryBuildAwayFromWall(pair, perp, walls) is DimLine built ? (built, merge) : null;
    }

    // 11: длинная перекрывает короткую с допуском CollinearGapMm, нормали друг на друга, |Δperp| ≤ perpMaxMm,
    // стены между не закрывают короткую.
    internal static bool IsNestedSpan(MergeFrame pair, IReadOnlyList<RoomHoleGridReach.Axis> walls, double perpMaxMm)
        => pair.OppositeShiftWithin(UnitManager.MmToFoot(perpMaxMm))
            && RoomHoleGridReach.CoversShortLine(
                pair.Frame.AlongMin,
                pair.Frame.AlongMax,
                pair.ItemAlongMin,
                pair.ItemAlongMax,
                DimensionThresholds.CollinearGapMm)
            && !BehindWalls(pair, walls);

    // Параллельные стены между линиями вместе закрывают короткую.
    private static bool BehindWalls(MergeFrame pair, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        bool sameLength = pair.Frame.Length == pair.Item.Length;
        (double frameAlongMin, double frameAlongMax, double framePerp) = sameLength
            ? pair.Frame.ProjectInto(pair.Item)
            : default;
        return RoomHoleGridReach.BlocksNested(
            pair.Frame.Span, pair.ItemAlongMin, pair.ItemAlongMax, pair.ItemPerpOffset,
            pair.Item.Span, frameAlongMin, frameAlongMax, framePerp,
            sameLength, walls);
    }

    // Зазор новой оси и запас сдвига каждой линии — MergeMinWallGapMm.
    // Встречные нормали — нормаль сдвига в сторону большего WallGapMm, равенство — нормаль рамы.
    private static DimLine? TryBuildAwayFromWall(MergeFrame pair, double perpOffset, IReadOnlyList<RoomHoleGridReach.Axis> walls)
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

        double gap = DimensionThresholds.MergeMinWallGapMm;
        return wallGapMm < gap
            || !StaysBeforeWall(pair.Frame.Span, perpOffset - pair.Frame.PerpOffset, walls, gap)
            || !StaysBeforeWall(pair.ItemSpan, perpOffset - pair.ItemPerpOffset, walls, gap)
            ? null
            : Build(pair, axis) with { WallGapMm = wallGapMm };
    }

    // До сдвига WallGapMm = 0, а шаги 07–12 переставляются — зазор меряется здесь. Луч — в сторону сдвига, вперёд или назад.
    private static bool StaysBeforeWall(
        RoomLineCornerJoin.AxisSpan span, double shiftFt, IReadOnlyList<RoomHoleGridReach.Axis> walls, double marginMm)
        => shiftFt >= 0
            ? ShiftAllowed(shiftFt, RoomHoleGridReach.AxisGapMm(span, walls), marginMm)
            : ShiftAllowed(-shiftFt, RoomHoleGridReach.AxisGapMm(span.Reversed, walls), marginMm);

    // Позже: порог и то, какая ось держит пару, неверные. Док — жадная склейка в AutoDimension-Rooms.md.
    private static bool KeepsParallelWall(MergeFrame pair, double newPerp)
    {
        bool opposite = pair.Frame.ShiftOpposes(pair.Item);
        double limitMm = opposite
            ? DimensionThresholds.OppositeShiftWallAxisMm
            : DimensionThresholds.SameShiftWallAxisMm;
        return HonorsWall(pair.Frame, pair.Frame.Direction, pair.Frame.ShiftNormal, pair.Frame.PerpOffset, newPerp, limitMm)
            && HonorsWall(pair.Item, pair.Frame.Direction, pair.Frame.ShiftNormal, pair.ItemPerpOffset, newPerp, limitMm);
    }

    private static bool HonorsWall(DimLine line, XYZ direction, XYZ shiftNormal, double linePerp, double newPerp, double limitMm)
    {
        foreach (double axis in AxesIn(line, direction, shiftNormal))
        {
            if (!RoomHoleGridReach.KeepsMergeWall(linePerp, axis, newPerp, limitMm))
            {
                return false;
            }
        }

        return true;
    }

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

    // Сдвиг ≤ WallGapMm − marginMm.
    private static bool ShiftAllowed(double shiftFt, int wallGapMm, double marginMm)
        => UnitManager.FootToWholeMm(shiftFt) <= wallGapMm - marginMm;

    // Направление — биссектриса. Отрезок прежней оси переносится в этот базис, положение середины сохраняется.
    // target — новая ось в базисе рамы, нормаль сдвига берётся с её стороны.
    // Помещения, хорды и Id — уникальные обеих; коэффициент веса — среднее двух. TraceId ставит принявший склейку.
    private static double ShareOf(DimLine line) => line.WeightShare ?? DimLineScore.WeightShare(line.Weight);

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
            Chords = [.. frame.Chords, .. item.Chords],
            OwnBoundaryElementIds = [.. frame.OwnBoundaryElementIds.Union(item.OwnBoundaryElementIds)],
            Adopted = DimLine.UnionAdopted(lines),
            WeightShare = (ShareOf(frame) + ShareOf(item)) / 2,
        };
    }

}

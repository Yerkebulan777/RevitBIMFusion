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

    internal enum JoinKind
    {
        Continue,
        Nested,
        Merge,
    }

    public static List<DimLine> MergeInsideRoom(IReadOnlyList<DimLine> roomLines, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        (List<DimLine> visibleLines, List<DimLine> invisibleLines) = SeparateInvisible(Stamp(roomLines, walls));
        List<DimLine> localMerged = MergeFixedPoint(
            visibleLines,
            UnitManager.MmToFoot(DimensionThresholds.ContourCollinearPerpMm),
            (left, right) => TryMergeInside(left, right, walls));
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    // 08: продолжение, вложение и слияние одним жадным проходом. Зазор и счёт — у всех линий до прохода.
    public static List<DimLine> Merge(
        IReadOnlyList<DimLine> rawLines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        DimensionReferenceCounter references)
        => MergeGreedy(
            [.. Stamp(rawLines, walls).Select(line => references.Scored(line with
            {
                WallGapMm = RoomHoleGridReach.AxisGapMm(line.Span, walls),
            }))],
            walls,
            references);

    // Очередь — по плотности граней, менее плотные первыми. Голова берёт соседа, чья склейка даёт больший DimLineScore;
    // склейка встаёт в конец очереди. Нет пары — линия остаётся, её ещё может взять другая.
    // Invisible и плотные (Critical) в проход не входят; плотная склейка дальше не склеивается.
    internal static List<DimLine> MergeGreedy(
        IReadOnlyList<DimLine> scoredLines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        DimensionReferenceCounter references)
    {
        double padFt = MergeEnvelopeFt;
        List<DimLine> lines = [.. scoredLines.OrderBy(static line => line.Score!.Value.RefsPerMetre)];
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

            near.Clear();
            index.Visit(Envelope(lines[head], padFt), candidate =>
            {
                if (candidate != head && alive[candidate])
                {
                    near.Add(candidate);
                }
            });
            near.Sort();

            DimLine? best = null;
            JoinKind bestKind = default;
            int partner = -1;
            foreach (int candidate in near)
            {
                if (TryJoin(lines[head], lines[candidate], walls) is (DimLine joined, JoinKind kind))
                {
                    DimLine scored = references.Scored(joined);
                    if (best is null || scored.Score!.Value.Total > best.Score!.Value.Total)
                    {
                        (best, bestKind, partner) = (scored, kind, candidate);
                    }
                }
            }

            if (best is null)
            {
                continue;
            }

            best = best with { TraceId = DimLineJournal.NextId(lines[head].TraceId, lines[partner].TraceId) };
            DimLineJournal.Note(DimLineStyles.CrossMerge, "#" + lines[head].TraceId + "+#" + lines[partner].TraceId
                + "→#" + best.TraceId + " " + bestKind + " score " + best.Score);
            alive[head] = false;
            alive[partner] = false;
            index.Remove(head);
            index.Remove(partner);
            lines.Add(best);
            alive.Add(true);
            Enlist(lines.Count - 1);
        }

        return [.. lines.Where((_, i) => alive[i])];

        void Enlist(int i)
        {
            if (lines[i].Weight != BoundaryWeight.Invisible && !lines[i].Score!.Value.Critical)
            {
                index.Add(i, Envelope(lines[i], padFt));
                queue.Enqueue(i);
            }
        }
    }

    // 05: до неподвижной точки, idx поглощает кандидатов с other > last. null — пара не склеивается.
    internal static List<DimLine> MergeFixedPoint(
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

        // Параллельны, |Δperp| ≤ perpMaxFt, нормали сдвига любые. Вдоль проверяет вызывающий.
        public bool ParallelWithin(double perpMaxFt)
            => VectorHelper.IsParallel(Frame.Direction, Item.Direction)
                && SegmentMergePredicate.WithinPerpGap(Frame.PerpOffset, ItemPerpOffset, perpMaxFt);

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

    // Ось — середина. Разрыв вдоль закрывает жадная склейка, не этот шаг.
    private static DimLine? TryMergeInside(DimLine left, DimLine right, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        double perpMm = BoundaryWeightExtensions.JoinPerpMm(
            DimensionThresholds.ContourCollinearPerpMm, left.Weight, right.Weight);
        return pair.SameShiftWithin(UnitManager.MmToFoot(perpMm)) && pair.AlongConnected(0)
            && KeepsParallelWall(pair, pair.MidPerpOffset)
            ? Build(pair, pair.SpanAt(pair.MidPerpOffset)) with { TraceId = DimLineJournal.NextId(pair.Frame.TraceId, pair.Item.TraceId) }
            : null;
    }

    // Вдоль, в базисе рамы: короткая внутри длинной с выступом торца ≤ CollinearGapMm — вложение; без перекрытия — продолжение;
    // перекрытие с большим выступом — слияние. Одна пара — один вариант.
    internal static JoinKind KindOf(double frameMin, double frameMax, double itemMin, double itemMax)
        => RoomHoleGridReach.CoversShortLine(frameMin, frameMax, itemMin, itemMax, DimensionThresholds.CollinearGapMm) ? JoinKind.Nested
            : itemMax <= frameMin || itemMin >= frameMax ? JoinKind.Continue
            : JoinKind.Merge;

    // Пороги слияния попутных у всех вариантов: пара (IsMergePair), зазор новой оси и запас сдвига — MergeMinWallGapMm,
    // 3000 мм от оси стены. Ось: слияние — самая дальняя, вложение и продолжение — середина. Вложенная за стенами остаётся.
    private static (DimLine Line, JoinKind Kind)? TryJoin(DimLine left, DimLine right, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        if (!IsMergePair(pair))
        {
            return null;
        }

        JoinKind kind = KindOf(pair.Frame.AlongMin, pair.Frame.AlongMax, pair.ItemAlongMin, pair.ItemAlongMax);
        if (kind == JoinKind.Nested && BehindWalls(pair, walls))
        {
            return null;
        }

        double perp = kind == JoinKind.Merge ? pair.FarthestPerpOffset : pair.MidPerpOffset;
        return TryBuildAwayFromWall(pair, perp, walls) is DimLine built ? (built, kind) : null;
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

    // Сдвиг ≤ WallGapMm − marginMm.
    private static bool ShiftAllowed(double shiftFt, int wallGapMm, double marginMm)
        => UnitManager.FootToWholeMm(shiftFt) <= wallGapMm - marginMm;

    // Направление — биссектриса. Отрезок прежней оси переносится в этот базис, положение середины сохраняется.
    // target — новая ось в базисе рамы, нормаль сдвига берётся с её стороны.
    // Помещения, хорды и Id — уникальные обеих; коэффициент веса — среднее двух. TraceId ставит вызывающий.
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
            MeanWeightShare = (frame.WeightShare + item.WeightShare) / 2,
        };
    }

}

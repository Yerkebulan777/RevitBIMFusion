using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Рама — более длинная. Охват вдоль — от крайней до крайней.
internal readonly record struct MergeFrame(DimLine Frame, DimLine Item, double ItemAlongMin, double ItemAlongMax, double ItemPerpOffset)
{
    public double AlongMin => Math.Min(Frame.AlongMin, ItemAlongMin);
    public double AlongMax => Math.Max(Frame.AlongMax, ItemAlongMax);
    // Перекрытие вдоль рамы и короткой линии до склейки: отрицательное — между ними зазор.
    public double AlongOverlap => Math.Min(Frame.AlongMax, ItemAlongMax) - Math.Max(Frame.AlongMin, ItemAlongMin);
    public double ItemLength => ItemAlongMax - ItemAlongMin;
    public double MidPerpOffset => (Frame.PerpOffset + ItemPerpOffset) / 2.0;

    // Нормали в одну сторону — дальняя по нормали рамы. Встречные — середина; торцы 09 берут LoserAxis.
    public double AxisPerp => Item.ShiftOpposes(Frame)
        ? MidPerpOffset
        : Math.Max(Frame.PerpOffset, ItemPerpOffset);

    // Встречные (09): ось проигравшего по счёту, как в проходе пар. Позиция — в базисе рамы.
    // Ось берётся с нормалью проигравшего: иначе новая линия смотрит на победителя.
    public (double Perp, RoomLineCornerJoin.AxisSpan Span) LoserAxis()
    {
        int order = RoomMergePair.SmallCompare(Frame, Item);
        bool frameLoses = order > 0;
        if (frameLoses)
        {
            double framePerp = Frame.PerpOffset;
            RoomLineCornerJoin.AxisSpan frameSpan = SpanAt(framePerp);
            return (framePerp, frameSpan);
        }

        double itemPerp = ItemPerpOffset;
        double flippedPerp = -itemPerp;
        RoomLineCornerJoin.AxisSpan itemSpan = new(Frame.Direction, Item.ShiftNormal, AlongMin, AlongMax, flippedPerp);
        return (itemPerp, itemSpan);
    }

    public RoomLineCornerJoin.AxisSpan SpanAt(double perpOffset)
        => new(Frame.Direction, Frame.ShiftNormal, AlongMin, AlongMax, perpOffset);

    // Короткая до склейки, в базисе рамы.
    public RoomLineCornerJoin.AxisSpan ItemSpan
        => new(Frame.Direction, Frame.ShiftNormal, ItemAlongMin, ItemAlongMax, ItemPerpOffset);

    // Параллельны, |Δperp| в целых мм ≤ порога, ровно порог берётся. Нормали сдвига любые. Вдоль проверяет вызывающий.
    public bool ParallelWithin(double perpMaxMm)
        => VectorHelper.IsParallel(Frame.Direction, Item.Direction)
            && UnitManager.WholeMmWithin(Frame.PerpOffset, ItemPerpOffset, perpMaxMm);

    // То же, нормали сдвига в одну сторону.
    public bool SameShiftWithin(double perpMaxMm) => ParallelWithin(perpMaxMm) && Frame.ShiftNormal.DotProduct(Item.ShiftNormal) > 0;

    // Попутные нормали — полный порог, встречные — половина (09 и 10).
    public double ByShift(double sameShiftMm) => Item.ShiftOpposes(Frame) ? sameShiftMm / 2.0 : sameShiftMm;

    public bool ParallelWithinByShift(double sameShiftMm) => ParallelWithin(ByShift(sameShiftMm));

    // Короткая внутри длинной: выступ каждого торца ≤ slackMm. Поперёк не проверяет.
    public bool CoversItem(double slackMm)
        => CoversShortLine(Frame.AlongMin, Frame.AlongMax, ItemAlongMin, ItemAlongMax, slackMm);

    // Концы совпадают: каждая лежит в другой с выступом ≤ slackMm (09, пары).
    public bool SameEnds(double slackMm)
        => CoversItem(slackMm) && CoversShortLine(ItemAlongMin, ItemAlongMax, Frame.AlongMin, Frame.AlongMax, slackMm);

    public bool AlongConnected(double gapFt)
        => SegmentMergePredicate.AlongConnected(Frame.AlongMin, Frame.AlongMax, ItemAlongMin, ItemAlongMax, gapFt);

    // Выступ каждого торца короткой ≤ slackMm. Ровно порог закрывает. Перекрытия нет — нет.
    private static bool CoversShortLine(double wallMin, double wallMax, double shortAlongMin, double shortAlongMax, double slackMm)
    {
        double overlap = Math.Min(shortAlongMax, wallMax) - Math.Max(shortAlongMin, wallMin);
        return overlap > 0
            && UnitManager.FootToWholeMm(wallMin - shortAlongMin) <= slackMm
            && UnitManager.FootToWholeMm(shortAlongMax - wallMax) <= slackMm;
    }

    public static MergeFrame Of(DimLine left, DimLine right)
    {
        (DimLine frame, DimLine item) = right.Length > left.Length ? (right, left) : (left, right);
        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = item.ProjectInto(frame);
        return new MergeFrame(frame, item, itemAlongMin, itemAlongMax, itemPerpOffset);
    }
}

// Политика пары: рама, ось этапа 07/09, стены, SmallCompare, nested (07–10 и проходы 09/11).
// Оркестрация очередей — RoomLineMerger; Filter зовёт тот же module, не internals merger.
internal static class RoomMergePair
{
    // Допуск замера: линии в этом пределе уже на одной оси, склейка её не сдвигает и порогов стен не ждёт.
    internal const double CollinearSameLineMm = 50;

    // Больше — sibling побеждает (09: пара и судья). Без записи в лог: его читают и пара, и судья.
    internal static int SmallCompare(DimLine line, DimLine sibling)
    {
        int byScore = DimLineScore.Compare(sibling.Score!.Value, line.Score!.Value);
        if (byScore != 0)
        {
            return byScore;
        }

        // Ничьей в паре 09 нет: длиннее (целые мм), затем нормаль вверх/влево, затем меньший TraceId.
        int byLength = UnitManager.FootToWholeMm(sibling.Length).CompareTo(UnitManager.FootToWholeMm(line.Length));
        return byLength != 0 ? byLength : DimLine.CompareTieBreak(line, sibling);
    }

    // Ось этапа 07/09: встречные — проигравший, попутные — дальняя по нормали.
    internal static RoomLineCornerJoin.AxisSpan PreferredInside(MergeFrame pair)
        => pair.Item.ShiftOpposes(pair.Frame)
            ? pair.LoserAxis().Span
            : pair.SpanAt(pair.AxisPerp);

    // Стеновые правила одни для всех склеек (07, 09, 10): свои стены, пол 300 мм, ось на линии, сдвиг.
    // preferred — ось этапа (PreferredInside / PreferredPlan). Возвращает ось (сдвинута ли) или причину отказа.
    internal static (RoomLineCornerJoin.AxisSpan? Axis, bool Shifted, string Why) WallRuledAxis(
        MergeFrame pair,
        RoomLineCornerJoin.AxisSpan preferred,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own,
        bool allowShift)
    {
        // Коллинеарные в пределах 50 мм: ось не сдвигается, свои стены и пол не проверяются.
        if (pair.ParallelWithin(CollinearSameLineMm))
        {
            return (preferred, false, string.Empty);
        }

        if (OwnWallMiss(pair, preferred.PerpOffset, own) is string ownMiss)
        {
            return (null, false, ownMiss);
        }

        if (NearWallBlock(pair, preferred, walls) is not PlanWallAxes.ParallelWallBlock block)
        {
            return (preferred, false, string.Empty);
        }

        // Ось держит стена — ось по одной из линий, сначала дальняя по нормали: на месте остаётся она, сдвигается вторая.
        if (AxisOnLine(pair, walls, own) is RoomLineCornerJoin.AxisSpan onLine)
        {
            return (onLine, false, string.Empty);
        }

        // Ни одна ось линии не подходит — сдвиг до 300 мм от стены, если он разрешён и линия пары ближе 500 мм.
        (RoomLineCornerJoin.AxisSpan? shiftedAxis, string? shiftWhy) = allowShift
            ? ShiftFromWall(pair, block, walls, own)
            : (null, null);
        if (shiftedAxis is RoomLineCornerJoin.AxisSpan shifted)
        {
            return (shifted, true, string.Empty);
        }

        string text = NearWallText(block);
        return (null, false, shiftWhy is null ? text : text + ", shift " + shiftWhy);
    }

    // Пол: ось ближе MergeWallAxisHardMinMm к стене. Линия в полосе (пол; 500) мм, которую стена перекрывает вдоль, — ось этой линии, без сдвига.
    // Линия ближе 500 мм, которую стена перекрывает вдоль, — ось ставится на 300 мм от стены. Сторона: для попутных — сторона пары,
    // для встречных — куда до параллельной стены дальше. Новая ось проходит те же правила, что любая другая, и NearOtherParallelWall.
    // why — причина отказа для лога; null, если сдвига не было или он прошёл.
    internal static (RoomLineCornerJoin.AxisSpan? Axis, string? Why) ShiftFromWall(
        MergeFrame pair,
        PlanWallAxes.ParallelWallBlock block,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own,
        int? shiftSide = null)
    {
        if (UnitManager.FootToWholeMm(block.Gap) >= DimensionThresholds.MergeWallAxisHardMinMm)
        {
            return (null, null);
        }

        double wallPerp = block.Wall.Start.DotProduct(pair.Frame.ShiftNormal);
        double frameMm = UnitManager.FootToWholeMm(Math.Abs(pair.Frame.PerpOffset - wallPerp));
        double itemMm = UnitManager.FootToWholeMm(Math.Abs(pair.ItemPerpOffset - wallPerp));
        bool frameFaces = PlanWallAxes.FacesLine(pair.Frame.Span, block.Wall);
        bool itemFaces = PlanWallAxes.FacesLine(pair.ItemSpan, block.Wall);
        bool frameNear = frameFaces && frameMm < DimensionThresholds.MergeWallAxisMinMm;
        bool itemNear = itemFaces && itemMm < DimensionThresholds.MergeWallAxisMinMm;

        // Линия в полосе, которую стена перекрывает вдоль, — склейка по её оси, сдвига нет: эту ось уже проверила AxisOnLine.
        // Линия, которой стена вдоль не идёт, в полосе и в «ближе 500» не считается. Сдвига нет, если ни одна перекрытая линия не ближе 500 мм.
        if ((frameFaces && InBand(frameMm)) || (itemFaces && InBand(itemMm)) || !(frameNear || itemNear))
        {
            return (null, null);
        }

        int side = shiftSide ?? (pair.Item.ShiftOpposes(pair.Frame)
            ? OpposeShiftSide(pair, walls)
            : pair.MidPerpOffset < wallPerp ? -1 : 1);
        double shiftedPerp = wallPerp + side * UnitManager.MmToFoot(DimensionThresholds.MergeWallAxisHardMinMm);
        RoomLineCornerJoin.AxisSpan shifted = pair.SpanAt(shiftedPerp);
        string? axisWhy = AxisMiss(pair, shifted, walls, own);
        if (axisWhy is not null)
        {
            return (null, axisWhy);
        }

        if (NearOtherParallelWall(shifted, pair.Frame.Span, pair.ItemSpan, wallPerp, walls) is PlanWallAxes.Axis other)
        {
            return (null, "other-wall " + other.HostId);
        }

        return (shifted, null);
    }

    // На 10 проверяется заданная ось: запасная ось не участвует в сравнении трёх позиций.
    internal static string? PlanAxisMiss(MergeFrame pair, RoomLineCornerJoin.AxisSpan axis,
        IReadOnlyList<PlanWallAxes.Axis> walls, ILookup<long, PlanWallAxes.Axis> own)
        => pair.ParallelWithin(CollinearSameLineMm) ? null : AxisMiss(pair, axis, walls, own);

    internal static (RoomLineCornerJoin.AxisSpan? Axis, string? Why) ShiftPlanAxis(
        MergeFrame pair, RoomLineCornerJoin.AxisSpan middle, IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own, int side)
    {
        string? why = null;
        double far = side > 0 ? Math.Max(pair.Frame.PerpOffset, pair.ItemPerpOffset) : Math.Min(pair.Frame.PerpOffset, pair.ItemPerpOffset);
        double near = side > 0 ? Math.Min(pair.Frame.PerpOffset, pair.ItemPerpOffset) : Math.Max(pair.Frame.PerpOffset, pair.ItemPerpOffset);
        foreach (double perp in new[] { far, middle.PerpOffset, near }.Distinct())
        {
            if (NearWallBlock(pair, pair.SpanAt(perp), walls) is not PlanWallAxes.ParallelWallBlock block)
            {
                continue;
            }

            (RoomLineCornerJoin.AxisSpan? shifted, string? miss) = ShiftFromWall(pair, block, walls, own, side);
            if (shifted is RoomLineCornerJoin.AxisSpan axis && PlanAxisMiss(pair, axis, walls, own) is null)
            {
                return (axis, null);
            }

            why = miss ?? why;
        }

        return (null, why);
    }

    // Свои стены — стены BoundaryElementId каждой линии пары. Ось не дальше OwnWallMaxMm от каждой своей параллельной стены.
    // Нормали сдвига не важны. null — стены держат.
    // Проход пар 09 проверяет ось проигравшей до сравнения счёта: newPerp — в базисе рамы.
    internal static string? OwnWallMiss(MergeFrame pair, double newPerp, ILookup<long, PlanWallAxes.Axis> own)
        => OwnWallAxisMiss(
            WallsOf(pair.Frame, own),
            WallsOf(pair.Item, own),
            pair.Frame.ShiftNormal,
            newPerp,
            pair.Frame.TraceId,
            pair.Item.TraceId);

    // null — ось не дальше порога от каждой своей параллельной стены обеих линий.
    // Иначе первое нарушение: сначала рама, потом вторая линия.
    internal static string? OwnWallAxisMiss(
        IEnumerable<PlanWallAxes.Axis> frameWalls,
        IEnumerable<PlanWallAxes.Axis> itemWalls,
        XYZ shiftNormal,
        double newPerp,
        int frameTraceId,
        int itemTraceId)
    {
        double limitMm = DimensionThresholds.OwnWallMaxMm;
        return OwnWallAxisMissOne(frameWalls, shiftNormal, newPerp, limitMm, frameTraceId)
            ?? OwnWallAxisMissOne(itemWalls, shiftNormal, newPerp, limitMm, itemTraceId);
    }

    private static string? OwnWallAxisMissOne(
        IEnumerable<PlanWallAxes.Axis> walls, XYZ shiftNormal, double newPerp, double limitMm, int traceId)
        => PlanWallAxes.FarOwnWall(walls, shiftNormal, newPerp, limitMm) is var (wall, gap)
            ? "wall-axis #" + traceId + " " + wall.HostId + " " + DimLineLogText.WholeMm(Math.Abs(gap)) + ">" + DimLineLogText.Mm(limitMm)
            : null;

    private static IEnumerable<PlanWallAxes.Axis> WallsOf(DimLine line, ILookup<long, PlanWallAxes.Axis> own)
        => line.BoundaryElementIds.SelectMany(id => own[ElementIdHelper.GetRaw(id)]);

    internal static double OwnWallScore(DimLine line, ILookup<long, PlanWallAxes.Axis> own)
    {
        double? farthest = null;
        foreach (PlanWallAxes.Axis wall in WallsOf(line, own))
        {
            if (!SegmentMergePredicate.ArePerpendicular(line.ShiftNormal, wall.Direction))
            {
                continue;
            }

            double gap = Math.Abs(line.PerpOffset - wall.Start.DotProduct(line.ShiftNormal));
            farthest = Math.Max(farthest ?? 0, gap);
        }

        return farthest is double distance ? DimPairScore.OwnWallShare(UnitManager.FootToWholeMm(distance)) : 0;
    }

    // Ось по одной из линий: сначала дальняя по нормали рамы, потом другая. null — обе нельзя.
    private static RoomLineCornerJoin.AxisSpan? AxisOnLine(
        MergeFrame pair,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own)
        => AxisIfFree(pair, Math.Max(pair.Frame.PerpOffset, pair.ItemPerpOffset), walls, own)
            ?? AxisIfFree(pair, Math.Min(pair.Frame.PerpOffset, pair.ItemPerpOffset), walls, own);

    private static RoomLineCornerJoin.AxisSpan? AxisIfFree(
        MergeFrame pair,
        double perp,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own)
    {
        RoomLineCornerJoin.AxisSpan axis = pair.SpanAt(perp);
        return AxisMiss(pair, axis, walls, own) is null ? axis : null;
    }

    private static PlanWallAxes.ParallelWallBlock? NearWallBlock(
        MergeFrame pair, RoomLineCornerJoin.AxisSpan axis, IReadOnlyList<PlanWallAxes.Axis> walls)
        => PlanWallAxes.BlockingParallelWall(axis, pair.Frame.Span, pair.ItemSpan, walls, DimensionThresholds.MergeWallAxisMinMm, DimensionThresholds.MergeWallAxisHardMinMm);

    // Встречные, сдвиг от стены: сторона — куда до параллельной стены дальше по минимуму (AxisGapMm от средней оси). Равенство — нормаль рамы.
    // Минимум, а не среднее: короткий простенок, от которого уходим, не должен проигрывать пустым пробам рядом.
    private static int OpposeShiftSide(MergeFrame pair, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        RoomLineCornerJoin.AxisSpan middle = pair.SpanAt(pair.MidPerpOffset);
        return PlanWallAxes.AxisGapMm(middle.Reversed, walls) > PlanWallAxes.AxisGapMm(middle, walls) ? -1 : 1;
    }

    // Встречные на 10: сторона нормали от средней оси по средней глубине до стен (AxisMeanGapMm) в обе стороны.
    // Сторона вверх (+Y) / влево (−X) берётся, если там глубже MergePreferredNormalMinDepthMm; иначе — более глубокая, равенство — нормаль рамы.
    // 1 — нормаль рамы, −1 — обратная. Note — для лога: проигравшая, знак, победившая.
    internal static (int Side, string Note) OpposeSide(MergeFrame pair, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        RoomLineCornerJoin.AxisSpan middle = pair.SpanAt(pair.MidPerpOffset);
        XYZ frontNormal = middle.ShiftNormal;
        XYZ backNormal = middle.Reversed.ShiftNormal;
        int front = PlanWallAxes.AxisMeanGapMm(middle, walls);
        int back = PlanWallAxes.AxisMeanGapMm(middle.Reversed, walls);
        int byDirection = DimLine.CompareShiftDirection(frontNormal, backNormal);
        int preferredGap = byDirection > 0 ? back : front;
        bool priority = byDirection != 0 && preferredGap > DimensionThresholds.MergePreferredNormalMinDepthMm;
        int side = (priority ? byDirection > 0 : back > front) ? -1 : 1;
        string cmp = priority ? "priority->" : side < 0 ? "<" : "<=";
        string note = side < 0
            ? OpposeNote(frontNormal, front, backNormal, back, cmp)
            : OpposeNote(backNormal, back, frontNormal, front, cmp);
        return (side, note);
    }

    private static string OpposeNote(XYZ loser, int loserGap, XYZ winner, int winnerGap, string cmp)
        => DimLineLogText.NormalLabel(loser) + ":" + FormatGap(loserGap) + cmp + DimLineLogText.NormalLabel(winner) + ":" + FormatGap(winnerGap);

    private static string FormatGap(int gapMm) => gapMm == int.MaxValue ? "max" : gapMm.ToString();

    // Почему ось не годится: свои стены или стена у оси. null — годится.
    private static string? AxisMiss(MergeFrame pair, RoomLineCornerJoin.AxisSpan axis, IReadOnlyList<PlanWallAxes.Axis> walls, ILookup<long, PlanWallAxes.Axis> own)
    {
        if (OwnWallMiss(pair, axis.PerpOffset, own) is string ownMiss)
        {
            return ownMiss;
        }

        if (NearWallBlock(pair, axis, walls) is PlanWallAxes.ParallelWallBlock block)
        {
            return NearWallText(block);
        }

        return null;
    }

    private static string NearWallText(PlanWallAxes.ParallelWallBlock block)
        => "near-wall " + block.Wall.HostId + " " + DimLineLogText.WholeMm(Math.Abs(block.Gap)) + "<" + block.BoundMm;

    // Есть ли параллельная стена ближе MergeWallAxisMinMm (500 мм) к новой оси, которая перекрывает линии пары вдоль (как пол).
    // Стена на той же линии, что и отброшенная (wallPerp), не считается: это та же стена, от которой ушли.
    private static PlanWallAxes.Axis? NearOtherParallelWall(
        RoomLineCornerJoin.AxisSpan shifted,
        RoomLineCornerJoin.AxisSpan frame,
        RoomLineCornerJoin.AxisSpan item,
        double wallPerp,
        IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        foreach (PlanWallAxes.Axis wall in walls)
        {
            if (!SegmentMergePredicate.ArePerpendicular(shifted.ShiftNormal, wall.Direction))
            {
                continue;
            }

            double perp = wall.Start.DotProduct(shifted.ShiftNormal);
            if (UnitManager.FootToWholeMm(Math.Abs(perp - wallPerp)) == 0)
            {
                continue;
            }

            if (UnitManager.FootToWholeMm(Math.Abs(perp - shifted.PerpOffset)) < DimensionThresholds.MergeWallAxisMinMm
                && PlanWallAxes.FacesPair(frame, item, wall))
            {
                return wall;
            }
        }

        return null;
    }

    // Зазор строго между полом и MergeWallAxisMinMm (целые мм).
    private static bool InBand(double gapMm)
        => gapMm > DimensionThresholds.MergeWallAxisHardMinMm && gapMm < DimensionThresholds.MergeWallAxisMinMm;

}

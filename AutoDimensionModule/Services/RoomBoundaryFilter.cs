using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryFilter
{
    private enum SideKind
    {
        Large,
        Main,
        Extra,
    }

    private static double SharedLengthTolerance => UnitManager.MmToFoot(DimensionThresholds.FilterLengthToleranceMm);

    // Nested: один проход.
    public static List<DimLine> MergeNested(
        IReadOnlyList<DimLine> lines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        LineFacts[] facts = Snapshot(lines);
        var drop = new bool[facts.Length];
        double nestedPadFt = UnitManager.MmToFoot(DimensionThresholds.FilterPairMaxPerpMm);

        MergeNestedSameSide(facts, drop, BuildNestedIndex(facts, nestedPadFt), nestedPadFt, walls);
        return Kept(facts, drop);
    }

    // После локальной склейки. Равная порогу тоже снимается: кусок, который слился, уже внутри длинной линии.
    public static List<DimLine> DropBelowPreMerge(IReadOnlyList<DimLine> lines)
        => Keep(lines, static line => LengthMm(line) > DimensionThresholds.PreMergeMinSegmentLengthMm);

    public static List<DimLine> DropShort(IReadOnlyList<DimLine> lines)
        => Keep(lines, static line => LengthMm(line) >= line.MinLengthMm());

    private static double LengthMm(DimLine line) => UnitManager.FootToWholeMm(line.Length);

    private static List<DimLine> Keep(IReadOnlyList<DimLine> lines, Func<DimLine, bool> keep)
    {
        var kept = new List<DimLine>(lines.Count);
        foreach (DimLine line in lines)
        {
            if (keep(line))
            {
                kept.Add(line);
            }
        }

        return kept;
    }

    // Shared (6.3): каждый проход — один фильтр; победителя пары выбирает DimLineScore.
    public static List<DimLine> DropShared(IReadOnlyList<DimLine> lines)
    {
        LineFacts[] facts = Snapshot(lines);
        var drop = new bool[facts.Length];
        Dictionary<ElementId, List<int>> byBoundaryElement = BuildBoundaryElementIndex(facts);
        DropSharedLargeDuplicates(facts, drop, byBoundaryElement);
        return Kept(facts, drop);
    }

    // Extra (6.4) малой комнаты.
    public static List<DimLine> DropExtra(IReadOnlyList<DimLine> lines)
    {
        LineFacts[] facts = Snapshot(lines);
        var drop = new bool[facts.Length];
        Dictionary<ElementId, List<int>> byBoundaryElement = BuildBoundaryElementIndex(facts);
        double extraPadFt = UnitManager.MmToFoot(DimensionThresholds.NestedSameElementsMaxGapMm);
        PlanXyIndex nestedIndex = BuildNestedIndex(facts, extraPadFt);
        DropSmallRoomExtras(facts, drop, byBoundaryElement, nestedIndex, extraPadFt);
        return Kept(facts, drop);
    }

    private static List<DimLine> Kept(LineFacts[] facts, bool[] drop)
    {
        var kept = new List<DimLine>();
        for (int index = 0; index < facts.Length; index++)
        {
            if (!drop[index])
            {
                kept.Add(facts[index].Line);
            }
        }

        return kept;
    }

    private static LineFacts[] Snapshot(IReadOnlyList<DimLine> lines)
    {
        var facts = new LineFacts[lines.Count];
        for (int index = 0; index < lines.Count; index++)
        {
            facts[index] = new LineFacts(lines[index]);
        }

        return facts;
    }

    private static Dictionary<ElementId, List<int>> BuildBoundaryElementIndex(LineFacts[] facts)
    {
        var index = new Dictionary<ElementId, List<int>>();
        for (int lineIndex = 0; lineIndex < facts.Length; lineIndex++)
        {
            foreach (ElementId id in facts[lineIndex].Line.BoundaryElementIds)
            {
                AddBoundaryIndex(index, id, lineIndex);
            }
        }

        return index;
    }

    private static void AddBoundaryIndex(Dictionary<ElementId, List<int>> index, ElementId id, int lineIndex)
    {
        if (id == ElementId.InvalidElementId)
        {
            return;
        }

        if (!index.TryGetValue(id, out List<int>? bucket))
        {
            bucket = [];
            index[id] = bucket;
        }

        if (!bucket.Contains(lineIndex))
        {
            bucket.Add(lineIndex);
        }
    }

    private static PlanXyIndex BuildNestedIndex(LineFacts[] facts, double padFt)
    {
        var index = new PlanXyIndex(padFt);
        for (int i = 0; i < facts.Length; i++)
        {
            index.Add(i, Envelope(facts[i].Line, padFt));
        }

        return index;
    }

    private static XyBox Envelope(DimLine line, double padFt)
    {
        var span = new RoomLineCornerJoin.AxisSpan(
            line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);
        return RoomLineCornerJoin.PaddedEnvelope(span, padFt);
    }

    // Shared: встречные, та же стена, та же длина. Только большие помещения.
    // Малые не трогаем — их ряд выбирает Extra. Победитель — DimLineScore, ничья оставляет обе.
    // Снятая линия отдаёт свои BoundaryElementId победителю. Ось и сегменты победителя те же.
    private static void DropSharedLargeDuplicates(
        LineFacts[] facts,
        bool[] drop,
        Dictionary<ElementId, List<int>> byBoundaryElement)
    {
        for (int lineIndex = 0; lineIndex < facts.Length; lineIndex++)
        {
            LineFacts line = facts[lineIndex];
            if (drop[lineIndex]
                || line.Side != SideKind.Large
                || line.LengthMm > DimensionThresholds.SharedBoundaryKeepLengthMm)
            {
                continue;
            }

            if (TryFindSharedWinner(byBoundaryElement, facts, drop, lineIndex, out int winner))
            {
                DimLine taken = facts[lineIndex].Line;
                facts[winner].Line = facts[winner].Line.WithAdoptedBoundaryElementIds(taken);
                foreach (ElementId id in taken.BoundaryElementIds)
                {
                    AddBoundaryIndex(byBoundaryElement, id, winner);
                }

                drop[lineIndex] = true;
            }
        }
    }

    private static bool TryFindSharedWinner(
        Dictionary<ElementId, List<int>> byBoundaryElement,
        LineFacts[] facts,
        bool[] drop,
        int lineIndex,
        out int winner)
    {
        LineFacts line = facts[lineIndex];
        double length = line.Line.Length;
        winner = 0;

        foreach (RoomBoundarySegment segment in line.Line.Segments)
        {
            if (!byBoundaryElement.TryGetValue(segment.BoundaryElementId, out List<int>? siblings))
            {
                continue;
            }

            foreach (int siblingIndex in siblings)
            {
                if (siblingIndex == lineIndex || drop[siblingIndex])
                {
                    continue;
                }

                LineFacts sibling = facts[siblingIndex];
                if (sibling.Side != SideKind.Large
                    || sibling.Line.Perpendicular.DotProduct(line.Line.Perpendicular) >= 0
                    || sibling.RoomId == line.RoomId)
                {
                    continue;
                }

                double siblingLengthFt = sibling.Line.Length;
                if (Math.Abs(siblingLengthFt - length) > SharedLengthTolerance)
                {
                    continue;
                }

                if (SiblingWins("shared", sibling, line))
                {
                    winner = siblingIndex;
                    return true;
                }
            }
        }

        return false;
    }

    // Nested: короткую поглощает самая длинная линия, которая сама её покрывает (зазор ≤ 1500 мм).
    // Если эта линия поглощена более длинной, которая короткую не покрывает, короткая остаётся.
    private static void MergeNestedSameSide(
        LineFacts[] facts,
        bool[] drop,
        PlanXyIndex nestedIndex,
        double nestedPadFt,
        IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        int count = facts.Length;
        var host = new int[count];
        for (int index = 0; index < count; index++)
        {
            host[index] = index;
        }

        for (int lineIndex = 0; lineIndex < count; lineIndex++)
        {
            if (drop[lineIndex])
            {
                continue;
            }

            int cover = lineIndex;
            _ = nestedIndex.Visit(Envelope(facts[lineIndex].Line, nestedPadFt), other =>
            {
                if (other != lineIndex
                    && !drop[other]
                    && Covers(facts[other], facts[lineIndex])
                    && IsBetterCover(facts, other, cover))
                {
                    cover = other;
                }

                return true;
            });
            host[lineIndex] = cover;
        }

        var groups = new Dictionary<int, List<int>>();
        for (int index = 0; index < count; index++)
        {
            if (drop[index])
            {
                continue;
            }

            int keeper = host[index];
            if (host[keeper] != keeper)
            {
                keeper = index;
            }

            if (!groups.TryGetValue(keeper, out List<int>? group))
            {
                group = [];
                groups[keeper] = group;
            }

            group.Add(index);
        }

        foreach (KeyValuePair<int, List<int>> entry in groups)
        {
            List<int> group = entry.Value;
            if (group.Count < 2)
            {
                continue;
            }

            int keeper = entry.Key;
            var lines = new List<DimLine>(group.Count) { facts[keeper].Line };
            foreach (int index in group)
            {
                if (index != keeper)
                {
                    lines.Add(facts[index].Line);
                }
            }

            facts[keeper] = new LineFacts(MergeNestedGroup(lines, walls));
            foreach (int index in group)
            {
                if (index != keeper)
                {
                    drop[index] = true;
                }
            }
        }
    }

    private static bool Covers(LineFacts cover, LineFacts inner)
    {
        DimLine coverGeom = cover.Line;
        DimLine innerGeom = inner.Line;
        if (!VectorHelper.IsParallel(coverGeom.Direction, innerGeom.Direction)
            || innerGeom.Perpendicular.DotProduct(coverGeom.Perpendicular) < 0)
        {
            return false;
        }

        (double alongMin, double alongMax, double perpOffset) = SegmentMergePredicate.ProjectInto(
            coverGeom.Direction,
            coverGeom.Perpendicular,
            innerGeom.Direction,
            innerGeom.Perpendicular,
            innerGeom.AlongMin,
            innerGeom.AlongMax,
            innerGeom.PerpOffset);

        double perpGapMm = UnitManager.FootToWholeMm(Math.Abs(perpOffset - coverGeom.PerpOffset));
        return IsInsideCoverAlong(coverGeom.AlongMin, coverGeom.AlongMax, alongMin, alongMax)
            && perpGapMm <= DimensionThresholds.FilterPairMaxPerpMm;
    }

    private static bool IsInsideCoverAlong(
        double coverAlongMinFt,
        double coverAlongMaxFt,
        double innerAlongMinFt,
        double innerAlongMaxFt) =>
        DimensionThresholds.IsInsideCoverAlongMm(
            UnitManager.FootToWholeMm(coverAlongMinFt),
            UnitManager.FootToWholeMm(coverAlongMaxFt),
            UnitManager.FootToWholeMm(innerAlongMinFt),
            UnitManager.FootToWholeMm(innerAlongMaxFt));

    // Длиннее. При той же длине — меньший индекс, чтобы равные взаимно вложенные линии не зациклились.
    private static bool IsBetterCover(LineFacts[] facts, int candidate, int current)
    {
        double candidateLength = facts[candidate].LengthMm;
        double currentLength = facts[current].LengthMm;
        if (candidateLength != currentLength)
        {
            return candidateLength > currentLength;
        }

        return candidate < current;
    }

    // Рама — покрывающая линия (lines[0]). Отступ — максимальный среди поглощённых, дальше от стены этой стороны.
    private static DimLine MergeNestedGroup(IReadOnlyList<DimLine> lines, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        DimLine frame = lines[0];
        double alongMin = frame.AlongMin;
        double alongMax = frame.AlongMax;
        double perpOffset = frame.PerpOffset;
        var segments = new List<RoomBoundarySegment>(frame.Segments.Count);
        var elementIds = new SortedSet<long>();

        foreach (DimLine item in lines)
        {
            (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = SegmentMergePredicate.ProjectInto(
                frame.Direction,
                frame.Perpendicular,
                item.Direction,
                item.Perpendicular,
                item.AlongMin,
                item.AlongMax,
                item.PerpOffset);
            alongMin = Math.Min(alongMin, itemAlongMin);
            alongMax = Math.Max(alongMax, itemAlongMax);
            perpOffset = Math.Max(perpOffset, itemPerpOffset);
            segments.AddRange(item.Segments);
            foreach (long elementId in item.DimensionElementIds)
            {
                _ = elementIds.Add(elementId);
            }
        }

        var from = new int[lines.Count];
        for (int index = 0; index < lines.Count; index++)
        {
            from[index] = lines[index].TraceId;
        }

        return RoomHolePairResolver.Measure(
            new DimLine(frame.Direction, frame.Perpendicular, alongMin, alongMax, perpOffset, segments)
            {
                OutwardNormal = frame.OutwardNormal,
                DimensionElementIds = elementIds.Count == 0 ? [] : [.. elementIds],
                TraceId = DimLineJournal.NextId(),
                TraceFrom = from,
                AdoptedBoundaryElementIds = DimLine.UnionAdoptedBoundaryElementIds(lines),
            },
            walls);
    }

    // Extra малой комнаты: габарит (самая длинная линия комнаты) внутри;
    // проёмы уходят на встречную сторону. Shared/Nested сюда не входят.
    private static void DropSmallRoomExtras(
        LineFacts[] facts,
        bool[] drop,
        Dictionary<ElementId, List<int>> byBoundaryElement,
        PlanXyIndex nestedIndex,
        double nestedPadFt)
    {
        MarkRoomMains(facts);
        for (int lineIndex = 0; lineIndex < facts.Length; lineIndex++)
        {
            if (drop[lineIndex])
            {
                continue;
            }

            if (HasLosingSmallRoomOpposite(byBoundaryElement, facts, drop, lineIndex)
                || IsExtraInsideOpposite(facts, drop, nestedIndex, nestedPadFt, lineIndex))
            {
                drop[lineIndex] = true;
            }
        }
    }

    private static void MarkRoomMains(LineFacts[] facts)
    {
        for (int index = 0; index < facts.Length; index++)
        {
            LineFacts line = facts[index];
            if (line.Side == SideKind.Large)
            {
                continue;
            }

            bool hasLonger = false;
            for (int other = 0; other < facts.Length; other++)
            {
                if (other == index || facts[other].Side == SideKind.Large || facts[other].RoomId != line.RoomId)
                {
                    continue;
                }

                if (facts[other].LengthMm > line.LengthMm)
                {
                    hasLonger = true;
                    break;
                }
            }

            line.Side = hasLonger ? SideKind.Extra : SideKind.Main;
        }
    }

    private static bool HasLosingSmallRoomOpposite(
        Dictionary<ElementId, List<int>> byBoundaryElement,
        LineFacts[] facts,
        bool[] drop,
        int lineIndex)
    {
        LineFacts line = facts[lineIndex];
        double length = line.Line.Length;

        foreach (RoomBoundarySegment segment in line.Line.Segments)
        {
            if (!byBoundaryElement.TryGetValue(segment.BoundaryElementId, out List<int>? siblings))
            {
                continue;
            }

            foreach (int siblingIndex in siblings)
            {
                if (siblingIndex == lineIndex || drop[siblingIndex])
                {
                    continue;
                }

                LineFacts sibling = facts[siblingIndex];
                if (sibling.Line.Perpendicular.DotProduct(line.Line.Perpendicular) >= 0
                    || sibling.RoomId == line.RoomId)
                {
                    continue;
                }

                double siblingLengthFt = sibling.Line.Length;
                bool sameLength = Math.Abs(siblingLengthFt - length) <= SharedLengthTolerance;
                if (line.Side != SideKind.Extra && !sameLength)
                {
                    continue;
                }

                if (LosesBySmallRoomCapacity(line, sibling, sameLength))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Extra внутри встречной линии: два inward-offset + стена.
    private static bool IsExtraInsideOpposite(
        LineFacts[] facts,
        bool[] drop,
        PlanXyIndex nestedIndex,
        double nestedPadFt,
        int lineIndex)
    {
        LineFacts line = facts[lineIndex];
        if (line.Side != SideKind.Extra)
        {
            return false;
        }

        bool inside = false;
        _ = nestedIndex.Visit(Envelope(line.Line, nestedPadFt), coverIndex =>
        {
            if (coverIndex == lineIndex || drop[coverIndex])
            {
                return true;
            }

            LineFacts cover = facts[coverIndex];
            DimLine lineGeom = line.Line;
            DimLine coverGeom = cover.Line;
            if (!VectorHelper.IsParallel(lineGeom.Direction, coverGeom.Direction)
                || coverGeom.Perpendicular.DotProduct(lineGeom.Perpendicular) >= 0)
            {
                return true;
            }

            (double alongMin, double alongMax, double perpOffset) = SegmentMergePredicate.ProjectInto(
                coverGeom.Direction,
                coverGeom.Perpendicular,
                lineGeom.Direction,
                lineGeom.Perpendicular,
                lineGeom.AlongMin,
                lineGeom.AlongMax,
                lineGeom.PerpOffset);

            double perpGapMm = UnitManager.FootToWholeMm(Math.Abs(perpOffset - coverGeom.PerpOffset));
            if (IsInsideCoverAlong(coverGeom.AlongMin, coverGeom.AlongMax, alongMin, alongMax)
                && perpGapMm < DimensionThresholds.NestedSameElementsMaxGapMm)
            {
                inside = true;
                return false;
            }

            return true;
        });

        return inside;
    }

    // Роли решают сразу: Extra уступает не-Extra, дубль Main на Large снимается.
    // Две Extra — DimLineScore, ничья оставляет обе.
    private static bool LosesBySmallRoomCapacity(LineFacts line, LineFacts other, bool sameLength)
    {
        if (line.Side == SideKind.Extra)
        {
            return other.Side != SideKind.Extra || SiblingWins("extra", other, line);
        }

        return line.Side == SideKind.Large && other.Side == SideKind.Main && sameLength;
    }

    // compare > 0 — одна строка с проигравшей. Ничья — строка с большим TraceId, чтобы пара не дублировалась.
    private static bool SiblingWins(string pass, LineFacts sibling, LineFacts line)
    {
        int compare = DimLineScore.Compare(sibling.Score, line.Score);
        if (compare > 0 || (compare == 0 && sibling.Line.TraceId > line.Line.TraceId))
        {
            DimLineJournal.Note(DimLineScore.Trace(sibling.Line.TraceId, line.Line.TraceId, pass, sibling.Score, line.Score));
        }

        return compare > 0;
    }

    private sealed class LineFacts
    {
        public LineFacts(DimLine line)
        {
            Line = line;
            Score = line.Score;
            RoomRef dominantRoom = line.Dominant.Room;
            RoomId = dominantRoom.Id;
            Side = UnitManager.FootSqToMeterSq(dominantRoom.IsoperimetricAreaFtSq) < DimensionThresholds.SmallRoomAreaM2
                ? SideKind.Main
                : SideKind.Large;
        }

        public DimLine Line { get; internal set; }
        public DimLineScore Score { get; }
        public double LengthMm => Score.LengthMm;
        public ElementId RoomId { get; }
        public SideKind Side { get; set; }
    }
}

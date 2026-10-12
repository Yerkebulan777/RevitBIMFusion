using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryFilter
{
    public static List<DimLine> DropShort(IReadOnlyList<DimLine> lines)
        => [.. lines.Where(static line => line.Weight != BoundaryWeight.Invisible
            && UnitManager.FootToWholeMm(line.Length) >= line.Weight.MinLengthMm(DimLineLogText.IsCardinal(line.Direction)))];

    // Вложенный охват и свои стены — условия пары. Нормали сдвига любые.
    // Общий BoundaryElementId — полный поперечный порог; без него — втрое меньше.
    // Свои стены смотрят ось линии с большим счётом до сравнения. Дальше порога пары нет.
    public static List<DimLine> DropOpposite(
        IReadOnlyList<DimLine> lines,
        DimensionReferenceCounter references,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        IReadOnlyList<RoomHoleGridReach.Axis> ownWalls,
        View view)
    {
        ILookup<long, RoomHoleGridReach.Axis> own = ownWalls.ToLookup(static wall => wall.HostId);
        LineFacts[] facts = [.. lines.Select(line => new LineFacts(line.WithFresh(view, references, walls, own)))];
        var drop = new bool[facts.Length];
        Dictionary<ElementId, List<int>> byBoundaryElement = BuildBoundaryElementIndex(facts);
        int[][] unshared = UnsharedClose(facts);
        OppositePass.Run(
            facts.Length,
            lineIndex => Candidates(byBoundaryElement, facts[lineIndex].Line, lineIndex, unshared[lineIndex]),
            (lineIndex, siblingIndex) => IsOppositePair(facts[lineIndex].Line, facts[siblingIndex].Line, own),
            (lineIndex, siblingIndex) => Judge(facts[lineIndex].Line, facts[siblingIndex].Line),
            (winner, loser) => TakeFrom(facts, byBoundaryElement, winner, loser, view, references, walls, own),
            drop);
        return Kept(facts, drop);
    }

    // Этап 07: проход пар, затем склейка торцами. Комната одна; > KeepIdsMax — снятие Id утеплителя.
    // ≤ MaxArea — полный проход пар (ось на проигравшем, reach, только перпендикулярные Id).
    // MaxArea < площадь ≤ KeepIdsMax — проход пар без чистки Id. Своих стен нет до дотягивания (11). Вес липкий.
    public static List<DimLine> ApplySmallRoom(
        IReadOnlyList<DimLine> lines,
        View view,
        DimensionReferenceCounter references,
        SmallRoomWalls walls)
    {
        double maxM2 = lines
            .SelectMany(static line => line.Rooms)
            .Select(static room => UnitManager.FootSqToMeterSq(room.IsoperimetricAreaFtSq))
            .DefaultIfEmpty(double.MaxValue)
            .Max();
        if (maxM2 > DimensionThresholds.SmallRoomWinnerKeepIdsMaxAreaM2)
        {
            var cleaned = new List<DimLine>(lines.Count);
            foreach (DimLine line in lines)
            {
                if (line.IsPerimeter || line.Weight != BoundaryWeight.Insulation)
                {
                    cleaned.Add(line);
                    continue;
                }

                DimLine withoutInsulation = WithoutInsulation(line, view);
                cleaned.Add(withoutInsulation.WithFresh(view, references, walls.GapWalls, walls.Own));
            }

            return cleaned;
        }

        bool stripParallel = maxM2 <= DimensionThresholds.SmallRoomWinnerMaxAreaM2;
        long[] roomIds = [.. lines
            .SelectMany(static line => line.Rooms)
            .Select(static room => ElementIdHelper.GetRaw(room.Id))
            .Distinct()
            .OrderBy(static id => id)];
        string areaM2 = maxM2.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        DimLineJournal.Note(DimLineStyles.SmallRoom, "small-room " + string.Join(",", roomIds) + " " + areaM2 + "м²");

        List<DimLine> afterPairs = DropSmallPairs(lines, view, references, walls, stripParallel);
        // Счёт и зазоры после торцов — как после пары (жизненный цикл Score на 07).
        return [.. RoomLineMerger.MergeInsideRoom(
            afterPairs,
            walls.GapWalls,
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm,
            opposeHalfPerp: true,
            own: walls.Own,
            score: line => references.Scored(line))
            .Select(line => line.WithFresh(view, references, walls.GapWalls, walls.Own))];
    }

    // В отличие от малого помещения, снятые Id должны понизить вес и не участвовать в запасном размере.
    private static DimLine WithoutInsulation(DimLine line, View view)
    {
        var removed = new HashSet<long>();
        BoundaryWeightSelection? selection = null;
        foreach (ElementId id in line.BoundaryElementIds)
        {
            long raw = ElementIdHelper.GetRaw(id);
            Element? element = view.Document.GetElement(id);
            if (element is Grid)
            {
                continue;
            }

            (BoundaryWeight weight, string reason) = BoundaryWeightResolver.ResolveWithWhy(element, view);
            if (weight == BoundaryWeight.Insulation)
            {
                removed.Add(raw);
                continue;
            }

            var candidate = new BoundaryWeightSelection(weight, raw, reason);
            selection = BoundaryWeightSelection.Choose(selection, candidate, line.HostId);
        }

        BoundaryWeightSelection selected = selection ?? new(BoundaryWeight.Invisible, 0, string.Empty);
        DimLineJournal.Note(DimLineStyles.SmallRoom, "#" + line.TraceId + " insulation "
            + string.Join(",", removed.OrderBy(static id => id)) + " weight=" + selected.Weight);
        return line with
        {
            OwnBoundaryElementIds = [.. line.OwnBoundaryElementIds.Where(id => !removed.Contains(ElementIdHelper.GetRaw(id)))],
            Adopted = line.Adopted.Where(pair => !removed.Contains(pair.Key)).ToDictionary(static pair => pair.Key, static pair => pair.Value),
            DimensionElementIds = [.. line.DimensionElementIds.Where(id => !removed.Contains(id))],
            StrippedIds = [.. line.StrippedIds.Where(id => !removed.Contains(id))],
            Weight = selected.Weight,
            HostId = selected.HostId,
            WeightWhy = selected.Why,
            WeightShare = null,
        };
    }

    // Проход пар: параллельные с совпадающими концами, |Δperp| ≤ SmallRoomCollinearPerpMm. Нормали любые.
    private static List<DimLine> DropSmallPairs(
        IReadOnlyList<DimLine> lines,
        View view,
        DimensionReferenceCounter references,
        SmallRoomWalls walls,
        bool stripParallel)
    {
        LineFacts[] facts = [.. lines.Select(line => new LineFacts(line.WithFresh(view, references, walls.GapWalls, walls.Own)))];
        var drop = new bool[facts.Length];
        OppositePass.Run(
            facts.Length,
            lineIndex => [.. Enumerable.Range(0, facts.Length).Where(other => other != lineIndex)],
            (lineIndex, siblingIndex) => IsSmallPair(facts[lineIndex].Line, facts[siblingIndex].Line, walls.Own),
            (lineIndex, siblingIndex) => JudgeSmall(facts[lineIndex].Line, facts[siblingIndex].Line),
            (winner, loser) => facts[winner].Line = stripParallel
                ? ToPerpendicularOnly(AbsorbOnLoser(facts[winner].Line, facts[loser].Line))
                : AbsorbOnLoser(facts[winner].Line, facts[loser].Line).WithFresh(view, references, walls.GapWalls, walls.Own),
            drop);
        if (!stripParallel)
        {
            return Kept(facts, drop);
        }

        // Линия без пары иначе осталась бы со своей параллельной стеной.
        return [.. Kept(facts, drop).Select(line => line.PerpendicularOnly ? line : ToPerpendicularOnly(line))];

        DimLine ToPerpendicularOnly(DimLine line)
        {
            DimLine reached = line.WithAdopted(
                RoomLineReach.Hosts(line, walls.ExtendAxes).Select(ElementIdHelper.Create),
                "reach");
            DimLine filtered = KeepOnlyPerpendicular(reached, walls.ById);
            if (!ReferenceEquals(filtered, reached))
            {
                DimLineJournal.Note(DimLineStyles.SmallRoom, "#" + filtered.TraceId + " perp "
                    + string.Join(",", filtered.BoundaryElementIds.Select(ElementIdHelper.GetRaw).OrderBy(static id => id)));
            }

            return (filtered with { PerpendicularOnly = true }).WithFresh(view, references, walls.GapWalls, walls.Own);
        }
    }

    // Параллельны, |Δperp| ≤ SmallRoomCollinearPerpMm (встречные нормали — вдвое меньше), примерно одинаковой длины:
    // каждый конец не дальше CollinearGapMm от конца соседки. Ось остаётся у проигравшей — её свои стены, как у выбора победителя.
    private static bool IsSmallPair(DimLine line, DimLine sibling, ILookup<long, RoomHoleGridReach.Axis> own)
    {
        MergeFrame pair = MergeFrame.Of(line, sibling);
        if (!pair.ParallelWithinByShift(DimensionThresholds.SmallRoomCollinearPerpMm)
            || !RoomHoleGridReach.CoversShortLine(
                pair.Frame.AlongMin, pair.Frame.AlongMax, pair.ItemAlongMin, pair.ItemAlongMax, DimensionThresholds.CollinearGapMm)
            || !RoomHoleGridReach.CoversShortLine(
                pair.ItemAlongMin, pair.ItemAlongMax, pair.Frame.AlongMin, pair.Frame.AlongMax, DimensionThresholds.CollinearGapMm))
        {
            return false;
        }

        DimLine loser = RoomMergePair.SmallCompare(line, sibling) > 0 ? line : sibling;
        if (KeptAxisMiss(line, sibling, loser, own) is not string miss)
        {
            return true;
        }

        DimLineJournal.Note(DimLineStyles.SmallRoom, "#" + sibling.TraceId + "+#" + line.TraceId + " " + miss);
        return false;
    }

    private static int JudgeSmall(DimLine line, DimLine sibling)
    {
        DimLineJournal.Note(DimLineStyles.SmallRoom, DimLineScore.Trace(
            sibling.TraceId, line.TraceId, "small-room", sibling.Score!.Value, line.Score!.Value,
            UnitManager.FootToWholeMm(sibling.Length), UnitManager.FootToWholeMm(line.Length)));
        return RoomMergePair.SmallCompare(line, sibling);
    }

    // Победитель забирает помещения, Id, свидетелей и снятые Id проигравшего. Счёт и вес пересчитывает вызывающий.
    private static DimLine Absorb(DimLine won, DimLine lost)
    {
        DimLine taken = won with
        {
            Rooms = DimLine.UnionRooms(won, lost),
            DimensionElementIds = DimLine.UnionDimensionElementIds([won, lost]),
            StrippedIds = [.. won.StrippedIds.Union(lost.StrippedIds)],
        };
        taken = taken.WithAdopted(
            lost.BoundaryElementIds,
            DimLineLogText.OppositeWhy(lost.Rooms.Select(static room => ElementIdHelper.GetRaw(room.Id))));
        return taken.WithAdopted(lost.DimensionElementIds.Select(ElementIdHelper.Create), string.Empty);
    }

    // Ось на стороне проигравшего. Встречные нормали: развернуть ShiftNormal в комнату (иначе с оси
    // проигравшего победитель смотрит наружу — ломает зазор и сторону текста).
    private static DimLine AbsorbOnLoser(DimLine won, DimLine lost)
    {
        (_, _, double lostPerp) = lost.ProjectInto(won);
        XYZ shift = won.ShiftNormal;
        double perp = lostPerp;
        if (won.ShiftOpposes(lost))
        {
            shift = shift.Negate();
            perp = -perp;
        }

        return Absorb(won, lost) with { ShiftNormal = shift, PerpOffset = perp };
    }

    // В Id победителя остаются только стены, перпендикулярные его линии. У стены бывает несколько осей
    // (Г-образная): хватает одной перпендикулярной. Неизвестный Id снимается.
    private static DimLine KeepOnlyPerpendicular(DimLine line, ILookup<long, RoomHoleGridReach.Axis> wallsById)
        => line.KeepBoundaryIds(raw => wallsById[raw].Any(wall => SegmentMergePredicate.ArePerpendicular(line.Direction, wall.Direction)));

    // Свои стены уже пропустили пару. Здесь только счёт: кто снимает кого.
    private static int Judge(DimLine line, DimLine sibling)
    {
        DimLineJournal.Note(DimLineStyles.Winner, DimLineScore.Trace(
            sibling.TraceId, line.TraceId, "winner", sibling.Score!.Value, line.Score!.Value,
            UnitManager.FootToWholeMm(sibling.Length), UnitManager.FootToWholeMm(line.Length)));
        return DimLineScore.Compare(sibling.Score!.Value, line.Score!.Value);
    }

    // Порог меряем от оси линии kept — той, что останется: у выбора победителя ось не двигается, у 07 — ось проигравшей. В базисе рамы.
    // ItemPerpOffset уже там: сырой PerpOffset при встречных нормалях смотрит в другую сторону.
    private static string? KeptAxisMiss(
        DimLine line, DimLine sibling, DimLine kept, ILookup<long, RoomHoleGridReach.Axis> own)
    {
        MergeFrame pair = MergeFrame.Of(line, sibling);
        double keptPerp = ReferenceEquals(kept, pair.Frame) ? pair.Frame.PerpOffset : pair.ItemPerpOffset;
        return RoomMergePair.OwnWallMiss(pair, keptPerp, own);
    }

    private static void TakeFrom(
        LineFacts[] facts,
        Dictionary<ElementId, List<int>> index,
        int winner,
        int loser,
        View view,
        DimensionReferenceCounter references,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        ILookup<long, RoomHoleGridReach.Axis> own)
    {
        DimLine won = facts[winner].Line;
        DimLine lost = facts[loser].Line;
        // Как у склейки: параллельные стены обычной линии победитель забирает законно, Attach их не снимает.
        DimLine taken = Absorb(won, lost) with { PerpendicularOnly = won.PerpendicularOnly && lost.PerpendicularOnly };
        facts[winner].Line = taken.WithFresh(view, references, walls, own);
        foreach (ElementId id in facts[winner].Line.BoundaryElementIds)
        {
            AddBoundaryIndex(index, id, winner);
        }
    }

    private static List<DimLine> Kept(LineFacts[] facts, bool[] drop)
        => [.. facts.Where((_, index) => !drop[index]).Select(static fact => fact.Line)];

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

    private static List<int> Candidates(
        Dictionary<ElementId, List<int>> byBoundaryElement,
        DimLine line,
        int lineIndex,
        int[] unshared)
    {
        SortedSet<int> seen = Shared(byBoundaryElement, line, lineIndex);
        List<int> siblings = [.. seen];
        foreach (int other in unshared)
        {
            if (seen.Add(other))
            {
                siblings.Add(other);
            }
        }

        return siblings;
    }

    // Без общего Id и уже внутри урезанного порога. После чужих Id полный порог даёт Shared.
    private static int[][] UnsharedClose(LineFacts[] facts)
    {
        double perpMax = DimensionThresholds.WinnerUnsharedMaxPerpMm;
        var near = new List<int>[facts.Length];
        // До прохода Id не меняются: множество каждой линии строится один раз, а не на каждую пару.
        var ids = new HashSet<ElementId>[facts.Length];
        for (int index = 0; index < facts.Length; index++)
        {
            near[index] = [];
            ids[index] = facts[index].Line.BoundaryElementIds;
        }

        for (int index = 0; index < facts.Length; index++)
        {
            DimLine line = facts[index].Line;
            for (int other = index + 1; other < facts.Length; other++)
            {
                DimLine sibling = facts[other].Line;
                if (ids[index].Overlaps(ids[other])
                    || !MergeFrame.Of(line, sibling).ParallelWithin(perpMax))
                {
                    continue;
                }

                near[index].Add(other);
                near[other].Add(index);
            }
        }

        return [.. near.Select(static list => list.ToArray())];
    }

    private static SortedSet<int> Shared(
        Dictionary<ElementId, List<int>> byBoundaryElement,
        DimLine line,
        int lineIndex)
    {
        var siblings = new SortedSet<int>();
        foreach (ElementId id in line.BoundaryElementIds)
        {
            if (!byBoundaryElement.TryGetValue(id, out List<int>? bucket))
            {
                continue;
            }

            foreach (int siblingIndex in bucket)
            {
                if (siblingIndex != lineIndex)
                {
                    _ = siblings.Add(siblingIndex);
                }
            }
        }

        return siblings;
    }

    // Пара: вложенность и свои стены. Стены смотрят ось линии с большим счётом — ось не двигается.
    // Дальше порога пары нет: сравнение и снятие не вызываются. Ничья оставляемой оси не имеет и идёт в сравнение.
    private static bool IsOppositePair(DimLine line, DimLine sibling, ILookup<long, RoomHoleGridReach.Axis> own)
    {
        double perpMm = BoundaryWeightExtensions.JoinPerpMm(
            line.BoundaryElementIds.Overlaps(sibling.BoundaryElementIds)
                ? DimensionThresholds.WinnerNestedMaxPerpMm
                : DimensionThresholds.WinnerUnsharedMaxPerpMm,
            line.Weight,
            sibling.Weight);
        if (!RoomMergePair.IsNestedSpan(MergeFrame.Of(line, sibling), perpMm))
        {
            return false;
        }

        int compare = DimLineScore.Compare(sibling.Score!.Value, line.Score!.Value);
        if (compare == 0)
        {
            return true;
        }

        if (KeptAxisMiss(line, sibling, compare > 0 ? sibling : line, own) is string miss)
        {
            DimLineJournal.Note(DimLineStyles.Winner, "#" + sibling.TraceId + "+#" + line.TraceId + " " + miss);
            return false;
        }

        return true;
    }

    // Оси стен для прохода 07: общие на прогон, строятся один раз, а не на каждое малое помещение.
    // Own — свои стены (как у шагов 11 и 12), ById — любые оси стены по Id, ExtendAxes — цели дотягивания.
    internal sealed class SmallRoomWalls(IReadOnlyList<RoomHoleGridReach.Axis> extendAxes, IReadOnlyList<RoomHoleGridReach.Axis> gapWalls)
    {
        public IReadOnlyList<RoomHoleGridReach.Axis> ExtendAxes { get; } = extendAxes;

        public IReadOnlyList<RoomHoleGridReach.Axis> GapWalls { get; } = gapWalls;

        public ILookup<long, RoomHoleGridReach.Axis> Own { get; } = extendAxes
            .Concat(gapWalls.Where(static wall => wall.HalfWidth == 0))
            .ToLookup(static wall => wall.HostId);

        public ILookup<long, RoomHoleGridReach.Axis> ById { get; } = extendAxes
            .Concat(gapWalls)
            .ToLookup(static wall => wall.HostId);
    }

    // После TakeFrom Score — уже с забранными помещениями и Id: следующая пара читает его.
    private sealed class LineFacts(DimLine scored)
    {
        public DimLine Line { get; internal set; } = scored;
    }
}

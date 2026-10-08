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

    // Проход в малом помещении, до дотягивания концов. Комната одна: её линии уже отобраны вызывающим.
    // Большая площадь — линии без изменений. Пара — только встречные по нормали сдвига, концы совпадают
    // в пределах CollinearGapMm; порога поперёк нет (3120×875: линии на 875 стоят в 2370 мм). Счёт — как у выбора победителя.
    // Проверки своих стен (OwnWallMaxMm), в отличие от 12, нет: оси ещё до дотягивания концов.
    // Победитель встаёт посередине между парой, забирает помещения и Id проигравшего. Каждая оставшаяся линия малого помещения,
    // с парой или без, получает перпендикулярные стены дотягивания (reach), затем в BoundaryElementId остаются только
    // перпендикулярные стены линии. Вес липкий: WithBoundaryWeight только повышает его по принятым Id, а снятые
    // параллельные Id (они часто и задают вес) его не понижают.
    public static List<DimLine> DropSmallOpposite(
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
        if (maxM2 > DimensionThresholds.SmallRoomWinnerMaxAreaM2)
        {
            return [.. lines];
        }

        long[] roomIds = [.. lines
            .SelectMany(static line => line.Rooms)
            .Select(static room => ElementIdHelper.GetRaw(room.Id))
            .Distinct()
            .OrderBy(static id => id)];
        string areaM2 = maxM2.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        DimLineJournal.Note(DimLineStyles.SmallWinner, "small-room " + string.Join(",", roomIds) + " " + areaM2 + "м²");

        LineFacts[] facts = [.. lines.Select(line => new LineFacts(line.WithFresh(view, references, walls.GapWalls, walls.Own)))];
        var drop = new bool[facts.Length];
        OppositePass.Run(
            facts.Length,
            lineIndex => [.. Enumerable.Range(0, facts.Length).Where(other => other != lineIndex)],
            (lineIndex, siblingIndex) => IsSmallPair(facts[lineIndex].Line, facts[siblingIndex].Line),
            (lineIndex, siblingIndex) => JudgeSmall(facts[lineIndex].Line, facts[siblingIndex].Line),
            (winner, loser) => facts[winner].Line = ToPerpendicularOnly(AbsorbMid(facts[winner].Line, facts[loser].Line)),
            drop);
        // Линия без пары (одна, вложенная короткая, ничья) иначе осталась бы со своей параллельной стеной.
        return [.. Kept(facts, drop).Select(line => line.PerpendicularOnly ? line : ToPerpendicularOnly(line))];

        DimLine ToPerpendicularOnly(DimLine line)
        {
            // Перпендикулярные стены, до которых дотянулось бы 08: у линии после снятия параллельных иначе нет Id.
            DimLine reached = line.WithAdopted(
                RoomLineReach.Hosts(line, walls.ExtendAxes).Select(ElementIdHelper.Create),
                "reach");
            DimLine filtered = KeepOnlyPerpendicular(reached, walls.ById);
            if (!ReferenceEquals(filtered, reached))
            {
                DimLineJournal.Note(DimLineStyles.SmallWinner, "#" + filtered.TraceId + " perp "
                    + string.Join(",", filtered.BoundaryElementIds.Select(ElementIdHelper.GetRaw).OrderBy(static id => id)));
            }

            return (filtered with { PerpendicularOnly = true }).WithFresh(view, references, walls.GapWalls, walls.Own);
        }
    }

    // Только встречные по нормали сдвига, перекрытые вдоль и примерно одинаковые: каждый конец не дальше CollinearGapMm от конца соседки.
    // Поперёк порога нет: помещение малое, встречные линии — его противоположные стены.
    private static bool IsSmallPair(DimLine line, DimLine sibling)
    {
        if (!line.ShiftOpposes(sibling) || !VectorHelper.IsParallel(line.Direction, sibling.Direction) || !IsFacing(line, sibling))
        {
            return false;
        }

        // Каждая покрывает другую с выступом торца ≤ порога: концы совпадают в пределах CollinearGapMm, перекрытие есть.
        RoomLineMerger.MergeFrame pair = RoomLineMerger.MergeFrame.Of(line, sibling);
        return RoomHoleGridReach.CoversShortLine(
                pair.Frame.AlongMin, pair.Frame.AlongMax, pair.ItemAlongMin, pair.ItemAlongMax, DimensionThresholds.CollinearGapMm)
            && RoomHoleGridReach.CoversShortLine(
                pair.ItemAlongMin, pair.ItemAlongMax, pair.Frame.AlongMin, pair.Frame.AlongMax, DimensionThresholds.CollinearGapMm);
    }

    // Нормали сдвига смотрят друг на друга: соседка впереди по нормали линии. Меряем по хордам, до сдвига 06:
    // в узком помещении сдвинутые линии уже прошли друг за друга (875 мм: 24925 и 24800). Две стороны короба — спиной, не пара.
    private static bool IsFacing(DimLine line, DimLine sibling)
        => BasePerp(sibling, line.ShiftNormal) > BasePerp(line, line.ShiftNormal);

    // Положение вдоль normal: середины Finish-хорд. Хорды есть у каждой линии помещения, нет только у периметра — он сюда не приходит.
    private static double BasePerp(DimLine line, XYZ normal)
        => line.Chords.Average(chord => (chord.GetEndPoint(0) + chord.GetEndPoint(1)).DotProduct(normal) / 2.0);

    private static int JudgeSmall(DimLine line, DimLine sibling)
    {
        DimLineJournal.Note(DimLineStyles.SmallWinner, DimLineScore.Trace(
            sibling.TraceId, line.TraceId, "small-winner", sibling.Score!.Value, line.Score!.Value));
        return DimLineScore.Compare(sibling.Score!.Value, line.Score!.Value);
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

    // Середина в базисе победителя (не длиннее — MergeFrame.Of сюда не подходит).
    private static DimLine AbsorbMid(DimLine won, DimLine lost)
    {
        (_, _, double lostPerp) = lost.ProjectInto(won);
        return Absorb(won, lost) with { PerpOffset = (won.PerpOffset + lostPerp) / 2.0 };
    }

    // В Id победителя остаются только стены, перпендикулярные его линии. У стены бывает несколько осей
    // (Г-образная): хватает одной перпендикулярной. Неизвестный Id снимается.
    private static DimLine KeepOnlyPerpendicular(DimLine line, ILookup<long, RoomHoleGridReach.Axis> wallsById)
        => line.KeepBoundaryIds(raw => wallsById[raw].Any(wall => SegmentMergePredicate.ArePerpendicular(line.Direction, wall.Direction)));

    // Свои стены уже пропустили пару. Здесь только счёт: кто снимает кого.
    private static int Judge(DimLine line, DimLine sibling)
    {
        DimLineJournal.Note(DimLineStyles.Winner, DimLineScore.Trace(
            sibling.TraceId, line.TraceId, "winner", sibling.Score!.Value, line.Score!.Value));
        return DimLineScore.Compare(sibling.Score!.Value, line.Score!.Value);
    }

    // Ось не двигается, порог меряем от оси линии, которая останется, в базисе рамы.
    // ItemPerpOffset уже там: сырой PerpOffset при встречных нормалях смотрит в другую сторону.
    private static string? KeptAxisMiss(
        DimLine line, DimLine sibling, DimLine winner, ILookup<long, RoomHoleGridReach.Axis> own)
    {
        RoomLineMerger.MergeFrame pair = RoomLineMerger.MergeFrame.Of(line, sibling);
        double keptPerp = ReferenceEquals(winner, pair.Frame) ? pair.Frame.PerpOffset : pair.ItemPerpOffset;
        return RoomLineMerger.OwnWallMiss(pair, keptPerp, own);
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
                    || !RoomLineMerger.MergeFrame.Of(line, sibling).ParallelWithin(perpMax))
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
        if (!RoomLineMerger.IsNestedSpan(RoomLineMerger.MergeFrame.Of(line, sibling), perpMm))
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
    // Own — свои стены (как у шагов 08 и 12), ById — любые оси стены по Id, ExtendAxes — цели дотягивания.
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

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
    // Большая площадь — линии без изменений. Пара — только встречные по нормали сдвига, вложенные
    // с фиксированным WinnerNestedMaxPerpMm (вес и общий Id порог не меняют). Счёт — как у выбора победителя.
    // Проверки своих стен (OwnWallMaxMm), в отличие от 12, нет: оси ещё до дотягивания концов.
    // Победитель забирает помещения и Id проигравшего, затем в BoundaryElementId остаются только
    // перпендикулярные стены линии. Вес при этом липкий: WithBoundaryWeight только повышает его по принятым Id,
    // а снятые параллельные Id (они часто и задают вес) его не понижают.
    public static List<DimLine> DropSmallOpposite(
        IReadOnlyList<DimLine> lines,
        View view,
        DimensionReferenceCounter references,
        IReadOnlyList<RoomHoleGridReach.Axis> gapWalls,
        IReadOnlyList<RoomHoleGridReach.Axis> extendAxes)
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

        if (lines.Count < 2)
        {
            return [.. lines];
        }

        ILookup<long, RoomHoleGridReach.Axis> own = extendAxes
            .Concat(gapWalls.Where(static wall => wall.HalfWidth == 0))
            .ToLookup(static wall => wall.HostId);
        var wallsById = new Dictionary<long, List<RoomHoleGridReach.Axis>>();
        foreach (RoomHoleGridReach.Axis wall in extendAxes.Concat(gapWalls))
        {
            if (wallsById.TryGetValue(wall.HostId, out List<RoomHoleGridReach.Axis>? known))
            {
                known.Add(wall);
            }
            else
            {
                wallsById.Add(wall.HostId, [wall]);
            }
        }

        LineFacts[] facts = [.. lines.Select(line => new LineFacts(line.WithFresh(view, references, gapWalls, own)))];
        var drop = new bool[facts.Length];
        OppositePass.Run(
            facts.Length,
            lineIndex => Others(lineIndex, facts.Length),
            (lineIndex, siblingIndex) => IsSmallPair(facts[lineIndex].Line, facts[siblingIndex].Line),
            (lineIndex, siblingIndex) => JudgeSmall(facts[lineIndex].Line, facts[siblingIndex].Line),
            (winner, loser) => TakeSmallFrom(facts, winner, loser, view, references, gapWalls, own, wallsById),
            drop);
        return Kept(facts, drop);
    }

    private static List<int> Others(int lineIndex, int count)
    {
        var others = new List<int>(count - 1);
        for (int other = 0; other < count; other++)
        {
            if (other != lineIndex)
            {
                others.Add(other);
            }
        }

        return others;
    }

    // Только встречные по нормали сдвига. Поперёк — фиксированный порог выбора победителя.
    private static bool IsSmallPair(DimLine line, DimLine sibling)
        => line.ShiftOpposes(sibling)
            && RoomLineMerger.IsNestedSpan(
                RoomLineMerger.MergeFrame.Of(line, sibling),
                DimensionThresholds.WinnerNestedMaxPerpMm);

    private static int JudgeSmall(DimLine line, DimLine sibling)
    {
        DimLineJournal.Note(DimLineStyles.SmallWinner, DimLineScore.Trace(
            sibling.TraceId, line.TraceId, "small-winner", sibling.Score!.Value, line.Score!.Value));
        return DimLineScore.Compare(sibling.Score!.Value, line.Score!.Value);
    }

    private static void TakeSmallFrom(
        LineFacts[] facts,
        int winner,
        int loser,
        View view,
        DimensionReferenceCounter references,
        IReadOnlyList<RoomHoleGridReach.Axis> gapWalls,
        ILookup<long, RoomHoleGridReach.Axis> own,
        Dictionary<long, List<RoomHoleGridReach.Axis>> wallsById)
    {
        DimLine won = facts[winner].Line;
        DimLine lost = facts[loser].Line;
        HashSet<ElementId> takenIds = lost.BoundaryElementIds;
        DimLine taken = won with
        {
            Rooms = DimLine.UnionRooms(won, lost),
            DimensionElementIds = DimLine.UnionDimensionElementIds([won, lost]),
        };
        taken = taken.WithAdopted(
            takenIds,
            DimLineLogText.OppositeWhy(lost.Rooms.Select(static room => ElementIdHelper.GetRaw(room.Id))));
        taken = taken.WithAdopted(lost.DimensionElementIds.Select(ElementIdHelper.Create), string.Empty);
        DimLine filtered = KeepOnlyPerpendicular(taken, wallsById);
        if (!ReferenceEquals(filtered, taken))
        {
            DimLineJournal.Note(DimLineStyles.SmallWinner, "#" + filtered.TraceId + " perp "
                + string.Join(",", filtered.BoundaryElementIds.Select(ElementIdHelper.GetRaw).OrderBy(static id => id)));
            DebugNoteRemoved(taken, filtered, wallsById);
        }

        facts[winner].Line = filtered.WithFresh(view, references, gapWalls, own);
    }

    // В Id победителя остаются только стены, перпендикулярные его линии. У стены бывает несколько осей
    // (Г-образная): хватает одной перпендикулярной. Неизвестный Id снимается.
    private static DimLine KeepOnlyPerpendicular(DimLine line, Dictionary<long, List<RoomHoleGridReach.Axis>> wallsById)
    {
        bool Keep(ElementId id)
            => wallsById.TryGetValue(ElementIdHelper.GetRaw(id), out List<RoomHoleGridReach.Axis>? walls)
                && walls.Any(wall => SegmentMergePredicate.ArePerpendicular(line.Direction, wall.Direction));
        ElementId[] ownKept = [.. line.OwnBoundaryElementIds.Where(Keep)];
        Dictionary<long, string>? adopted = null;
        foreach (KeyValuePair<long, string> pair in line.Adopted)
        {
            if (wallsById.TryGetValue(pair.Key, out List<RoomHoleGridReach.Axis>? walls)
                && walls.Any(wall => SegmentMergePredicate.ArePerpendicular(line.Direction, wall.Direction)))
            {
                (adopted ??= new Dictionary<long, string>()).Add(pair.Key, pair.Value);
            }
        }

        adopted ??= new Dictionary<long, string>();
        return ownKept.Length == line.OwnBoundaryElementIds.Count && adopted.Count == line.Adopted.Count
            ? line
            : line with { OwnBoundaryElementIds = ownKept, Adopted = adopted };
    }

    // Временная диагностика: что именно снял фильтр и почему. Тег для чистки в конце.
    private static void DebugNoteRemoved(
        DimLine taken,
        DimLine filtered,
        Dictionary<long, List<RoomHoleGridReach.Axis>> wallsById)
    {
        var kept = new HashSet<long>(filtered.BoundaryElementIds.Select(ElementIdHelper.GetRaw));
        foreach (long raw in taken.BoundaryElementIds.Select(ElementIdHelper.GetRaw).OrderBy(static id => id))
        {
            if (kept.Contains(raw))
            {
                continue;
            }

            string why = "unknown";
            if (wallsById.TryGetValue(raw, out List<RoomHoleGridReach.Axis>? walls))
            {
                double dot = walls.Min(wall => Math.Abs(taken.Direction.DotProduct(wall.Direction)));
                why = "dot=" + dot.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            }

            DimLineJournal.Note(DimLineStyles.SmallWinner, "[DEBUG-SW1] #" + taken.TraceId + " drop " + raw + " " + why);
        }
    }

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
        HashSet<ElementId> takenIds = lost.BoundaryElementIds;
        DimLine taken = won with
        {
            Rooms = DimLine.UnionRooms(won, lost),
            DimensionElementIds = DimLine.UnionDimensionElementIds([won, lost]),
        };
        taken = taken.WithAdopted(
            takenIds,
            DimLineLogText.OppositeWhy(lost.Rooms.Select(static room => ElementIdHelper.GetRaw(room.Id))));
        taken = taken.WithAdopted(lost.DimensionElementIds.Select(ElementIdHelper.Create), string.Empty);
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

    // После TakeFrom Score — уже с забранными помещениями и Id: следующая пара читает его.
    private sealed class LineFacts(DimLine scored)
    {
        public DimLine Line { get; internal set; } = scored;
    }
}

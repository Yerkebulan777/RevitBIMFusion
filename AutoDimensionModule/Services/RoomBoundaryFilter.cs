using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryFilter
{
    // 04: склеиваются только хорды одного веса — иначе слабый вес склейки снял бы на 05 линию стены.
    public static List<DimLine> MergeFinishChords(IReadOnlyList<DimLine> chords, DimLineContext context)
        => [.. chords
            .GroupBy(static chord => chord.Weight)
            .SelectMany(group => RoomLineMerger.MergeInsideRoom(
                [.. group],
                context,
                DimensionThresholds.FinishCollinearMergeMm,
                DimensionThresholds.FinishCollinearMergeMm))];

    public static List<DimLine> DropShort(IReadOnlyList<DimLine> lines)
        => [.. lines.Where(static line => line.Weight != BoundaryWeight.Invisible
            && UnitManager.FootToWholeMm(line.Length) >= line.Weight.MinLengthMm(DimLineLogText.IsCardinal(line.Direction)))];

    // Этап 09: проход пар, затем склейка торцами. Комната одна; > KeepIdsMax — снятие Id утеплителя
    // и только предпроход дубликатов проёмов (без общего прохода пар).
    // ≤ MaxArea — полный проход пар (ось на проигравшем, reach, только перпендикулярные Id).
    // MaxArea < площадь ≤ KeepIdsMax — проход пар без чистки Id. Дотягивание (08) уже собрало свои стены. Вес липкий.
    public static List<DimLine> ApplySmallRoom(
        IReadOnlyList<DimLine> lines,
        DimLineContext context)
    {
        double maxM2 = lines
            .SelectMany(static line => line.Rooms)
            .Select(static room => UnitManager.FootSqToMeterSq(room.IsoperimetricAreaFtSq))
            .DefaultIfEmpty(double.MaxValue)
            .Max();
        if (maxM2 > DimensionThresholds.SmallRoomWinnerKeepIdsMaxAreaM2)
        {
            if (maxM2 < double.MaxValue)
            {
                string skipM2 = maxM2.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                DimLineJournal.Note(DimLineStyles.SmallRoom, "skip-pairs " + skipM2 + "м²");
            }

            // Дубли проёмов отсеиваются при любой площади. Судят только линии RoomHole: счёт (Fresh) нужен лишь им,
            // а без двух таких линий предпроход не запускается.
            int[] holes = [.. Enumerable.Range(0, lines.Count).Where(index => lines[index].Weight == BoundaryWeight.RoomHole)];
            DimLine[] keptLines = [.. lines];
            var dropped = new bool[lines.Count];
            if (holes.Length >= 2)
            {
                LineFacts[] facts = [.. holes.Select(index => new LineFacts(context.Fresh(lines[index])))];
                var holeDrop = new bool[holes.Length];
                DropRoomHoleDuplicates(facts, holeDrop, context.Own);
                for (int hole = 0; hole < holes.Length; hole++)
                {
                    dropped[holes[hole]] = holeDrop[hole];
                    keptLines[holes[hole]] = lines[holes[hole]] with { Oppose = facts[hole].Line.Oppose };
                }
            }

            return [.. keptLines
                .Where((_, index) => !dropped[index])
                .Select(line => line.IsPerimeter || line.Weight != BoundaryWeight.Insulation
                    ? line
                    : context.Fresh(WithoutInsulation(line, context.View)))];
        }

        bool stripParallel = maxM2 <= DimensionThresholds.SmallRoomWinnerMaxAreaM2;
        long[] roomIds = [.. lines
            .SelectMany(static line => line.Rooms)
            .Select(static room => ElementIdHelper.GetRaw(room.Id))
            .Distinct()
            .OrderBy(static id => id)];
        string areaM2 = maxM2.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        DimLineJournal.Note(DimLineStyles.SmallRoom, "small-room " + string.Join(",", roomIds) + " " + areaM2 + "м²");

        List<DimLine> afterPairs = DropSmallPairs(lines, context, stripParallel);
        // Счёт и зазоры после торцов — как после пары (жизненный цикл Score на 09).
        return [.. RoomLineMerger.MergeInsideRoom(
            afterPairs,
            context,
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm,
            smallRoom: true)
            .Select(context.Fresh)];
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
        };
    }

    // Проход пар: параллельные с совпадающими концами, |Δperp| ≤ SmallRoomCollinearPerpMm. Нормали любые.
    private static List<DimLine> DropSmallPairs(
        IReadOnlyList<DimLine> lines,
        DimLineContext context,
        bool stripParallel)
    {
        LineFacts[] facts = [.. lines.Select(line => new LineFacts(context.Fresh(line)))];
        var drop = new bool[facts.Length];
        IReadOnlyList<int> Shared(int lineIndex) => [.. Enumerable.Range(0, facts.Length).Where(other => other != lineIndex)];
        DropRoomHoleDuplicates(facts, drop, context.Own);
        OppositePass.Run(
            facts.Length,
            Shared,
            (lineIndex, siblingIndex) => IsSmallPair(facts[lineIndex].Line, facts[siblingIndex].Line, context.Own),
            (lineIndex, siblingIndex) => JudgeSmall(facts[lineIndex].Line, facts[siblingIndex].Line),
            (winner, loser) => facts[winner].Line = stripParallel
                ? ToPerpendicularOnly(AbsorbOnLoser(facts[winner].Line, facts[loser].Line))
                : context.Fresh(AbsorbOnLoser(facts[winner].Line, facts[loser].Line)),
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
                RoomLineReach.Hosts(line, context.WallAxes).Select(ElementIdHelper.Create),
                "reach");
            DimLine filtered = KeepOnlyPerpendicular(reached, context.ById);
            if (!ReferenceEquals(filtered, reached))
            {
                DimLineJournal.Note(DimLineStyles.SmallRoom, "#" + filtered.TraceId + " perp "
                    + string.Join(",", filtered.BoundaryElementIds.Select(ElementIdHelper.GetRaw).OrderBy(static id => id)));
            }

            return context.Fresh(filtered with { PerpendicularOnly = true });
        }
    }

    // Предпроход: встречные дубликаты проёмов просто удаляются. Чистое удаление без захвата Id —
    // достаточно обычного цикла: счёт и вес не меняются, повторное судейство OppositePass не требуется.
    // Каждая неупорядоченная пара смотрится один раз, отказ — одной строкой roomhole-skip с первой причиной.
    private static void DropRoomHoleDuplicates(LineFacts[] facts, bool[] drop, ILookup<long, PlanWallAxes.Axis> own)
    {
        for (int lineIndex = 0; lineIndex < facts.Length; lineIndex++)
        {
            for (int siblingIndex = lineIndex + 1; siblingIndex < facts.Length; siblingIndex++)
            {
                if (drop[lineIndex] || drop[siblingIndex])
                {
                    continue;
                }

                DimLine line = facts[lineIndex].Line;
                DimLine sibling = facts[siblingIndex].Line;
                if (RoomHolePairMiss(line, sibling, own) is string miss)
                {
                    if (line.Weight == BoundaryWeight.RoomHole || sibling.Weight == BoundaryWeight.RoomHole)
                    {
                        (int first, int second) = line.TraceId < sibling.TraceId ? (lineIndex, siblingIndex) : (siblingIndex, lineIndex);
                        DimLineJournal.Note(DimLineStyles.SmallRoom,
                            "#" + facts[first].Line.TraceId + "+#" + facts[second].Line.TraceId + " roomhole-skip " + miss);
                    }

                    continue;
                }

                int compare = RoomHoleCompare(line, sibling);
                if (compare == 0)
                {
                    continue;
                }

                int loser = compare > 0 ? lineIndex : siblingIndex;
                int winner = compare > 0 ? siblingIndex : lineIndex;
                drop[loser] = true;
                // Ось и Id не меняются; исход пары нужен снимку, чтобы нарисовать победителя.
                facts[winner].Line = facts[winner].Line with { Oppose = "roomhole-dup #" + facts[loser].Line.TraceId };
                DimLineJournal.Note(DimLineStyles.SmallRoom,
                    "#" + facts[loser].Line.TraceId + "→#" + facts[winner].Line.TraceId + " roomhole-dup");
            }
        }
    }

    // Параллельны, |Δperp| ≤ SmallRoomCollinearPerpMm (встречные нормали — вдвое меньше), примерно одинаковой длины:
    // каждый конец не дальше CollinearGapMm от конца соседки. Ось остаётся у проигравшей — проверяются её свои стены.
    private static bool IsSmallPair(DimLine line, DimLine sibling, ILookup<long, PlanWallAxes.Axis> own)
    {
        MergeFrame pair = MergeFrame.Of(line, sibling);
        if (FramePairMiss(pair, pair.ByShift(DimensionThresholds.SmallRoomCollinearPerpMm), DimensionThresholds.CollinearGapMm) is not null)
        {
            return false;
        }

        DimLine loser = RoomMergePair.SmallCompare(line, sibling) > 0 ? line : sibling;
        if (WallsKeepMiss(pair, loser, own) is string miss)
        {
            int firstTrace = Math.Min(line.TraceId, sibling.TraceId);
            int secondTrace = Math.Max(line.TraceId, sibling.TraceId);
            DimLineJournal.Note(DimLineStyles.SmallRoom, "#" + firstTrace + "+#" + secondTrace + " " + miss);
            return false;
        }

        return true;
    }

    // Встречные дубликаты проёма: обе RoomHole, поперёк — полный SmallRoomCollinearPerpMm без половины
    // за встречность, концы совпадают. Свои стены проверяются на оси проигравшего по счёту/TraceId.
    // Null — пара; иначе первая причина отказа для roomhole-skip.
    private static string? RoomHolePairMiss(DimLine line, DimLine sibling, ILookup<long, PlanWallAxes.Axis> own)
    {
        if (line.Weight != BoundaryWeight.RoomHole || sibling.Weight != BoundaryWeight.RoomHole)
        {
            return "weight=" + line.Weight + "/" + sibling.Weight;
        }

        if (!line.ShiftOpposes(sibling))
        {
            return "normals";
        }

        MergeFrame pair = MergeFrame.Of(line, sibling);
        if (FramePairMiss(pair, DimensionThresholds.SmallRoomCollinearPerpMm, DimensionThresholds.CollinearGapMm) is string miss)
        {
            return miss;
        }

        DimLine loser = RoomHoleCompare(line, sibling) > 0 ? line : sibling;
        return WallsKeepMiss(pair, loser, own);
    }

    // Общая геометрия пары: направления, поперёк в целых мм, концы. Null — сошлась.
    private static string? FramePairMiss(MergeFrame pair, double perpMm, double endsMm)
    {
        if (!VectorHelper.IsParallel(pair.Frame.Direction, pair.Item.Direction))
        {
            return "angle";
        }

        if (!pair.ParallelWithin(perpMm))
        {
            return "perp " + DimLineLogText.WholeMm(Math.Abs(pair.Frame.PerpOffset - pair.ItemPerpOffset)) + ">" + DimLineLogText.Mm(perpMm);
        }

        return pair.SameEnds(endsMm) ? null : "ends";
    }

    // Свои стены держат ось проигравшего, иначе причина отказа. Рама уже построена вызывающим.
    // ItemPerpOffset уже в базисе рамы: сырой PerpOffset при встречных нормалях смотрит в другую сторону.
    private static string? WallsKeepMiss(MergeFrame pair, DimLine loser, ILookup<long, PlanWallAxes.Axis> own)
    {
        // Ссылки те же, что передали в MergeFrame.Of: рама — одна из двух линий.
        double keptPerp = ReferenceEquals(loser, pair.Frame) ? pair.Frame.PerpOffset : pair.ItemPerpOffset;
        return RoomMergePair.OwnWallMiss(pair, keptPerp, own);
    }

    // Счёт решает; ничья (|Δ| < 0,05) — нормаль вверх/влево, затем меньший TraceId (раньше создана). Длина не участвует:
    // тождество дубликата задают совпадающие концы, а не длина.
    private static int RoomHoleCompare(DimLine line, DimLine sibling)
    {
        int byScore = DimLineScore.Compare(sibling.Score!.Value, line.Score!.Value);
        return byScore != 0 ? byScore : DimLine.CompareTieBreak(line, sibling);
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
            EnteredRooms = DimLine.UnionEnteredRooms(won, lost),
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
    private static DimLine KeepOnlyPerpendicular(DimLine line, ILookup<long, PlanWallAxes.Axis> wallsById)
        => line.KeepBoundaryIds(raw => wallsById[raw].Any(wall => SegmentMergePredicate.ArePerpendicular(line.Direction, wall.Direction)));

    private static List<DimLine> Kept(LineFacts[] facts, bool[] drop)
        => [.. facts.Where((_, index) => !drop[index]).Select(static fact => fact.Line)];

    private sealed class LineFacts(DimLine scored)
    {
        public DimLine Line { get; internal set; } = scored;
    }
}

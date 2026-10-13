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

    // Этап 07: проход пар, затем склейка торцами. Комната одна; > KeepIdsMax — снятие Id утеплителя.
    // ≤ MaxArea — полный проход пар (ось на проигравшем, reach, только перпендикулярные Id).
    // MaxArea < площадь ≤ KeepIdsMax — проход пар без чистки Id. Своих стен нет до дотягивания (09). Вес липкий.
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
            var cleaned = new List<DimLine>(lines.Count);
            foreach (DimLine line in lines)
            {
                if (line.IsPerimeter || line.Weight != BoundaryWeight.Insulation)
                {
                    cleaned.Add(line);
                    continue;
                }

                cleaned.Add(context.Fresh(WithoutInsulation(line, context.View)));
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

        List<DimLine> afterPairs = DropSmallPairs(lines, context, stripParallel);
        // Счёт и зазоры после торцов — как после пары (жизненный цикл Score на 07).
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
            WeightShare = null,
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
        OppositePass.Run(
            facts.Length,
            lineIndex => [.. Enumerable.Range(0, facts.Length).Where(other => other != lineIndex)],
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

    // Параллельны, |Δperp| ≤ SmallRoomCollinearPerpMm (встречные нормали — вдвое меньше), примерно одинаковой длины:
    // каждый конец не дальше CollinearGapMm от конца соседки. Ось остаётся у проигравшей — проверяются её свои стены.
    private static bool IsSmallPair(DimLine line, DimLine sibling, ILookup<long, PlanWallAxes.Axis> own)
    {
        MergeFrame pair = MergeFrame.Of(line, sibling);
        if (!pair.ParallelWithinByShift(DimensionThresholds.SmallRoomCollinearPerpMm)
            || !pair.SameEnds(DimensionThresholds.CollinearGapMm))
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
    private static DimLine KeepOnlyPerpendicular(DimLine line, ILookup<long, PlanWallAxes.Axis> wallsById)
        => line.KeepBoundaryIds(raw => wallsById[raw].Any(wall => SegmentMergePredicate.ArePerpendicular(line.Direction, wall.Direction)));

    // Порог меряем от оси проигравшей: на 07 она останется. В базисе рамы.
    // ItemPerpOffset уже там: сырой PerpOffset при встречных нормалях смотрит в другую сторону.
    private static string? KeptAxisMiss(
        DimLine line, DimLine sibling, DimLine kept, ILookup<long, PlanWallAxes.Axis> own)
    {
        MergeFrame pair = MergeFrame.Of(line, sibling);
        double keptPerp = ReferenceEquals(kept, pair.Frame) ? pair.Frame.PerpOffset : pair.ItemPerpOffset;
        return RoomMergePair.OwnWallMiss(pair, keptPerp, own);
    }

    private static List<DimLine> Kept(LineFacts[] facts, bool[] drop)
        => [.. facts.Where((_, index) => !drop[index]).Select(static fact => fact.Line)];

    private sealed class LineFacts(DimLine scored)
    {
        public DimLine Line { get; internal set; } = scored;
    }
}

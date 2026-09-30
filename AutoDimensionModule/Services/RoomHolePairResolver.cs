using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomHolePairResolver
{
    internal static DimLine Measure(DimLine line, IReadOnlyList<RoomHoleGridReach.Axis> walls)
        => line with { WallGapMm = RoomHoleGridReach.AxisGapMm(line.Span, walls) };

    internal static List<(int Winner, int Loser)> Winners(IReadOnlyList<DimLine> lines, IReadOnlyList<DimLineScore> scores)
    {
        var decided = new List<(int Winner, int Loser)>();
        foreach ((int left, int right) in CollectGreedyPairs(lines))
        {
            DimLineScore leftScore = scores[left];
            DimLineScore rightScore = scores[right];
            DimLineJournal.Note(DimLineScore.Trace(lines[left].TraceId, lines[right].TraceId, "holes", leftScore, rightScore));
            int compare = DimLineScore.Compare(leftScore, rightScore);
            if (compare > 0)
            {
                decided.Add((left, right));
            }
            else if (compare < 0)
            {
                decided.Add((right, left));
            }
        }

        return decided;
    }

    private static List<(int Left, int Right)> CollectGreedyPairs(IReadOnlyList<DimLine> lines)
    {
        List<int> holeIndices = [.. Enumerable.Range(0, lines.Count).Where(index => IsPureRoomHole(lines[index]))];

        // leftIndex не меняется по всему внутреннему rightPos-перебору ниже, а каждый rightIndex
        // повторяется на разных leftPos — ElementIds/длину (FootToWholeMm)/Dominant (сканирует
        // Segments) считаем один раз на индекс, а не на каждую пару.
        Dictionary<int, HoleLineInfo> infoByIndex = holeIndices.ToDictionary(
            static index => index,
            index => new HoleLineInfo(lines[index].BoundaryElementIds, UnitManager.FootToWholeMm(lines[index].Length), lines[index].Dominant));

        var candidates = new SortedSet<(double PerpGapMm, double LenDiffMm, int Left, int Right)>();

        for (int leftPos = 0; leftPos < holeIndices.Count; leftPos++)
        {
            int leftIndex = holeIndices[leftPos];

            for (int rightPos = leftPos + 1; rightPos < holeIndices.Count; rightPos++)
            {
                int rightIndex = holeIndices[rightPos];

                if (!TryPair(
                        lines[leftIndex],
                        lines[rightIndex],
                        infoByIndex[leftIndex],
                        infoByIndex[rightIndex],
                        out double perpGapMm,
                        out double lenDiffMm))
                {
                    continue;
                }

                // holeIndices возрастают: leftIndex < rightIndex.
                _ = candidates.Add((perpGapMm, lenDiffMm, leftIndex, rightIndex));
            }
        }

        var used = new HashSet<int>();
        var pairs = new List<(int Left, int Right)>();

        foreach ((_, _, int left, int right) in candidates)
        {
            if (used.Contains(left) || used.Contains(right))
            {
                continue;
            }

            _ = used.Add(left);
            _ = used.Add(right);
            pairs.Add((left, right));
        }

        return pairs;
    }

    // Вес линии после дотягивания может стать лучше RoomHole. Чистота пары — только сегменты.
    private static bool IsPureRoomHole(DimLine line)
        => line.Segments.Count > 0
            && line.Segments.All(static segment => segment.Weight == BoundaryWeight.RoomHole);

    private readonly record struct HoleLineInfo(HashSet<ElementId> ElementIds, double LengthMm, RoomBoundarySegment Dominant);

    private static bool TryPair(
        DimLine left,
        DimLine right,
        HoleLineInfo leftInfo,
        HoleLineInfo rightInfo,
        out double perpGapMm,
        out double lenDiffMm)
    {
        perpGapMm = 0;
        lenDiffMm = 0;

        if (!leftInfo.ElementIds.Overlaps(rightInfo.ElementIds)
            || left.Perpendicular.DotProduct(right.Perpendicular) >= 0
            || !VectorHelper.IsParallel(left.Direction, right.Direction))
        {
            return false;
        }

        DimLine longer = leftInfo.LengthMm >= rightInfo.LengthMm ? left : right;
        DimLine other = ReferenceEquals(longer, left) ? right : left;

        (_, _, double projectedPerp) = other.ProjectInto(longer);

        double perpGapFt = Math.Abs(projectedPerp - longer.PerpOffset);
        perpGapMm = UnitManager.FootToWholeMm(perpGapFt);
        lenDiffMm = Math.Abs(leftInfo.LengthMm - rightInfo.LengthMm);

        return leftInfo.Dominant.Room.Id == rightInfo.Dominant.Room.Id
            || perpGapMm <= DimensionThresholds.FilterPairMaxPerpMm;
    }
}

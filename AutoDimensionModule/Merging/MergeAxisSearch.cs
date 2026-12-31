using AutoDimensionModule.Lines;
using AutoDimensionModule.Walls;
using GeometryUtils;
using RevitUtils.Helpers;
using static AutoDimensionModule.Merging.RoomMergePair;

namespace AutoDimensionModule.Merging;

internal struct MergeAxisBudget
{
    internal const double StopScore = 5.0 / 9;
    internal const double SoftScore = 3.0 / 9;
    private int? _remaining;
    internal readonly bool Done => _remaining == 0;

    // Count distinct attempts, including rejections. Improvements never restart the budget.
    internal void Record(double? total)
    {
        if (total >= StopScore)
        {
            _remaining = 0;
        }
        else if (_remaining > 0)
        {
            _remaining--;
        }
        else if (_remaining is null && total >= SoftScore)
        {
            _remaining = 3;
        }
    }
}

internal sealed class MergeAxisSearch(MergeFrame pair, DimLineContext context, IReadOnlyList<DimLine> lines,
    DimLine left, DimLine right, List<PlanWallAxes.Axis> obstacles)
{
    internal readonly record struct Trial(double Offset, string Kind, WallRange? Range = null, bool Reverse = false);

    internal DimLine? Best { get; set; }
    internal bool HasValidGeometry { get; set; }

    internal IEnumerable<Trial> Additional(double? floor)
    {
        double half = Math.Abs(pair.Frame.PerpOffset - pair.ItemPerpOffset) / 2;
        bool tryInterior = half > UnitManager.MmToFoot(500) + SegmentMergePredicate.AlmostEqualTolerance;
        WallRange? range = HasValidGeometry ? null : FindWallRange(pair, context.Own);
        if (range is { IsEmpty: true } || (!tryInterior && range is null && Best is null))
        {
            yield break;
        }

        HashSet<long> seen = [];
        bool Fresh(double offset) => seen.Add((long)Math.Round(UnitManager.FootToMm(offset) * 1000));
        Fresh(pair.Frame.PerpOffset);
        Fresh(pair.ItemPerpOffset);
        Fresh(pair.MidPerpOffset);
        if (floor.HasValue)
        {
            Fresh(floor.Value);
        }

        if (tryInterior)
        {
            double step = UnitManager.MmToFoot(100);
            for (int i = 1; i * step < half; i++)
            {
                for (int sign = 1; sign >= -1; sign -= 2)
                {
                    double offset = pair.MidPerpOffset + sign * (i * step);
                    if ((range is null || range.Value.Contains(offset)) && Fresh(offset))
                    {
                        yield return new(offset, "between", Range: range);
                    }
                }
            }
        }

        // An interval narrower than the step can lie entirely between two samples.
        if (Best is null && range is { } available)
        {
            foreach (double offset in available.Candidates())
            {
                if (Fresh(offset))
                {
                    yield return new(offset, "range", Range: available);
                }
            }
        }

        if (Best is not { } origin)
        {
            yield break;
        }

        double start = origin.ProjectInto(pair.Frame).PerpOffset;
        int signForward = origin.ShiftNormal.DotProduct(pair.Frame.ShiftNormal) < 0 ? -1 : 1;
        int gap = GapMm(origin.Span);
        if (gap < 100)
        {
            signForward *= -1;
            gap = GapMm(origin.Span.Reversed);
        }

        for (int mm = 100; mm <= Math.Min(1000, gap); mm += 100)
        {
            double offset = start + signForward * UnitManager.MmToFoot(mm);
            if ((range is null || range.Value.Contains(offset)) && Fresh(offset))
            {
                yield return new(offset, "shift", range);
            }
        }
    }

    private int GapMm(AxisSpan axis)
    {
        obstacles.Clear();
        foreach (DimLine other in lines)
        {
            if (ReferenceEquals(other, left) || ReferenceEquals(other, right)
                || (VectorHelper.IsParallel(axis.ShiftNormal, other.ShiftNormal) && other.ShiftNormal.DotProduct(axis.ShiftNormal) >= 0))
            {
                continue;
            }

            PlanWallAxes.Axis wall = PlanWallAxes.ToAxis(other);
            if (PlanWallAxes.HasObstacleAhead(axis, wall))
            {
                obstacles.Add(wall);
            }
        }

        return obstacles.Count == 0
            ? context.MeasureGapMm(axis)
            : PlanWallAxes.MeasureScoreGapMm(axis, context.GapObstacles, obstacles);
    }
}

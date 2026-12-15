using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Предел пролёта склейки (этапы 11 и 12): соседние в цепочке элементы двух линий стоят вдоль оси не ближе DuplicateShortSegmentMaxMm.
// Положение элемента вдоль размерной линии — крайние угловые точки его плана (Outline), а не замеренные грани: грани известны не для каждой
// стены и меняются с осью. Элемент из списков обеих линий — общая привязка: он разделяет соседей и в пролёт не входит.
internal static class MergeSpanRule
{
    private const int FrameLine = 1;
    private const int ItemLine = 2;

    // Угловые точки так близко лежат в одной плоскости — это одна привязка цепочки (стены, примыкающие торец к грани).
    private static readonly double SamePlaneFt = UnitManager.MmToFoot(1);

    // The shortest span between neighbours of different lines; null when every one holds the limit.
    internal static OppositeSegment? FindShort(MergeFrame pair, DimLineContext context)
    {
        HashSet<long> frame = pair.Frame.MergeHostIds;
        HashSet<long> item = pair.Item.MergeHostIds;
        XYZ direction = pair.Frame.Direction;
        OutlineObstacleSet? outlines = context.GapObstacles as OutlineObstacleSet;
        List<Corner> corners = [];
        foreach (long host in frame.Union(item))
        {
            IEnumerable<PlanWallAxes.Axis> axes = context.Own[host];
            if (PlanWallAxes.IsAuxiliaryHost(axes))
            {
                continue;
            }

            // Without an outline (a test double, a host the snapshot does not carry) the wall axis gives the same rectangle.
            (double Min, double Max) extent = outlines is null ? (double.PositiveInfinity, double.NegativeInfinity) : Extent(outlines.OutlinesOf(direction, host), direction);
            if (extent.Min > extent.Max)
            {
                extent = AxisExtent(axes, direction);
            }

            if (extent.Min > extent.Max || extent.Max < pair.AlongMin - SamePlaneFt || extent.Min > pair.AlongMax + SamePlaneFt)
            {
                continue;
            }

            int line = frame.Contains(host) ? item.Contains(host) ? FrameLine | ItemLine : FrameLine : ItemLine;
            corners.Add(new(extent.Min, line, host));
            corners.Add(new(extent.Max, line, host));
        }

        corners.Sort(static (left, right) => left.Along.CompareTo(right.Along));
        OppositeSegment? closest = null;
        (double Along, int Line, long Host) prior = (0, 0, 0);
        for (int i = 0; i < corners.Count;)
        {
            Corner first = corners[i];
            var reference = (Along: first.Along, Line: first.Line, Host: first.Host);
            int next = i + 1;
            for (; next < corners.Count && corners[next].Along - first.Along <= SamePlaneFt; next++)
            {
                reference.Line |= corners[next].Line;
            }

            // Neighbours of different lines: the span between their nearest corner points holds the limit.
            bool neighbours = prior.Line != 0 && (prior.Line & reference.Line) == 0 && (prior.Line | reference.Line) == (FrameLine | ItemLine);
            if (neighbours)
            {
                double gapMm = UnitManager.FootToMm(first.Along - prior.Along, 9);
                var segment = new OppositeSegment(prior.Line == FrameLine ? prior.Host : reference.Host, prior.Line == FrameLine ? reference.Host : prior.Host, gapMm);
                if (segment.IsShort && (closest is not { } best || gapMm < best.SegmentMm))
                {
                    closest = segment;
                }
            }

            prior = reference;
            i = next;
        }

        return closest;
    }

    // Corner points of plan outlines projected on the dimension line.
    private static (double Min, double Max) Extent(IReadOnlyList<LabelQuad> outlines, XYZ along)
    {
        double min = double.PositiveInfinity;
        double max = double.NegativeInfinity;
        foreach (LabelQuad outline in outlines)
        {
            double centre = (outline.Center.X * along.X) + (outline.Center.Y * along.Y);
            double half = (outline.HalfWidth * Math.Abs((outline.Axis.X * along.X) + (outline.Axis.Y * along.Y)))
                + (outline.HalfHeight * Math.Abs((outline.Up.X * along.X) + (outline.Up.Y * along.Y)));
            min = Math.Min(min, centre - half);
            max = Math.Max(max, centre + half);
        }

        return (min, max);
    }

    // The rectangle a wall axis with its half-width makes in plan; a wall skew to the line has no reference on it and gives nothing.
    private static (double Min, double Max) AxisExtent(IEnumerable<PlanWallAxes.Axis> axes, XYZ along)
    {
        double min = double.PositiveInfinity;
        double max = double.NegativeInfinity;
        foreach (PlanWallAxes.Axis axis in axes)
        {
            double forward = (axis.Direction.X * along.X) + (axis.Direction.Y * along.Y);
            double across = (axis.Direction.Y * along.X) - (axis.Direction.X * along.Y);
            if (Math.Abs(forward) >= SegmentMergePredicate.AlmostEqualTolerance && Math.Abs(across) >= SegmentMergePredicate.AlmostEqualTolerance)
            {
                continue;
            }

            double centre = ((axis.Start.X + (axis.Direction.X * axis.Length / 2)) * along.X) + ((axis.Start.Y + (axis.Direction.Y * axis.Length / 2)) * along.Y);
            double half = (Math.Abs(forward) * axis.Length / 2) + (Math.Abs(across) * axis.HalfWidth);
            min = Math.Min(min, centre - half);
            max = Math.Max(max, centre + half);
        }

        return (min, max);
    }

    private readonly record struct Corner(double Along, int Line, long Host);
}

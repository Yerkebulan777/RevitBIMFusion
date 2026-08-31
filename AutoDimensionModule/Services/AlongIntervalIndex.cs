using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal sealed class AlongIntervalIndex
{
    private readonly XYZ _along;
    private readonly List<Entry> _entries = [];

    private readonly record struct Entry(double Min, double Max, PlanElementOutline Box);

    internal AlongIntervalIndex(XYZ along, IEnumerable<PlanElementOutline> obstacles)
    {
        _along = along;
        foreach (PlanElementOutline box in obstacles)
        {
            Add(box);
        }
    }

    internal void Add(PlanElementOutline box)
    {
        (double min, double max) = ProjectInterval(box, _along);
        _entries.Add(new Entry(min, max, box));
    }

    internal bool AnyIntersects(PlanElementOutline candidate)
    {
        (double queryMin, double queryMax) = ProjectInterval(candidate, _along);
        foreach (Entry entry in _entries)
        {
            if (!IntervalsOverlap(queryMin, queryMax, entry.Min, entry.Max))
            {
                continue;
            }

            if (candidate.Intersects(entry.Box))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IntervalsOverlap(double leftMin, double leftMax, double rightMin, double rightMax) =>
        leftMax >= rightMin && rightMax >= leftMin;

    internal static bool CenterIntervalsOverlap(double leftU, double leftWidth, double rightU, double rightWidth)
    {
        double halfLeft = leftWidth / 2;
        double halfRight = rightWidth / 2;
        return IntervalsOverlap(leftU - halfLeft, leftU + halfLeft, rightU - halfRight, rightU + halfRight);
    }

    internal static (double Min, double Max) ProjectInterval(PlanElementOutline box, XYZ along)
    {
        double p0 = box.Min.DotProduct(along);
        double p1 = box.Max.DotProduct(along);
        double p2 = (box.Min.X * along.X) + (box.Max.Y * along.Y);
        double p3 = (box.Max.X * along.X) + (box.Min.Y * along.Y);
        return (
            Math.Min(Math.Min(p0, p1), Math.Min(p2, p3)),
            Math.Max(Math.Max(p0, p1), Math.Max(p2, p3)));
    }
}

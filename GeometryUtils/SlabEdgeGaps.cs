using Autodesk.Revit.DB;

namespace GeometryUtils;

public static class SlabEdgeGaps
{
    private const double JoinTolerance = 1e-6;

    // Parts of the slab outline with no parallel wall within coverDistance; they stand in for missing facade walls.
    // An open piece at an edge end must exceed coverDistance, so a slab overhang at a corner is not a gap.
    public static List<WallContourSourceSegment> Uncovered(
        IReadOnlyList<(XYZ Start, XYZ End)> slabEdges,
        long slabId,
        IReadOnlyList<WallContourSourceSegment> walls,
        double coverDistance,
        double minLength,
        double parallelSin)
    {
        var gaps = new List<WallContourSourceSegment>();
        foreach ((XYZ start, XYZ end) in MergeCollinear(slabEdges, parallelSin))
        {
            double length = start.DistanceTo(end);
            if (length < minLength)
            {
                continue;
            }

            XYZ direction = (end - start) / length;
            var covered = new List<(double From, double To)>();
            foreach (WallContourSourceSegment wall in walls)
            {
                if (Math.Abs(PlanarMath.CrossZ(direction, wall.WallDirection)) > parallelSin
                    || !TryNearPart(wall, start, direction, coverDistance, out XYZ nearStart, out XYZ nearEnd))
                {
                    continue;
                }

                double a = (nearStart - start).DotProduct(direction);
                double b = (nearEnd - start).DotProduct(direction);
                covered.Add((Math.Max(0, Math.Min(a, b)), Math.Min(length, Math.Max(a, b))));
            }

            double cursor = 0;
            foreach ((double from, double to) in covered.Where(static span => span.To > span.From).OrderBy(static span => span.From))
            {
                AddGap(cursor, from);
                cursor = Math.Max(cursor, to);
            }

            AddGap(cursor, length);

            void AddGap(double from, double to)
            {
                bool atEnd = from <= 0 || to >= length;
                if (to - from < minLength || (atEnd && to - from <= coverDistance))
                {
                    return;
                }

                gaps.Add(new WallContourSourceSegment(slabId, start + (direction * from), start + (direction * to), direction));
            }
        }

        return gaps;
    }

    // The outer boundary encloses the largest area; a hole's loop can be longer but never larger.
    public static IReadOnlyList<(XYZ Start, XYZ End)>? LargestLoop(IEnumerable<IReadOnlyList<(XYZ Start, XYZ End)>> loops)
        => loops.OrderByDescending(static loop => Math.Abs(loop.Sum(static edge => PlanarMath.CrossZ(edge.Start, edge.End)))).FirstOrDefault();

    // The part of a wall whose perpendicular distance to the edge line stays within coverDistance.
    private static bool TryNearPart(WallContourSourceSegment wall, XYZ origin, XYZ direction, double coverDistance, out XYZ nearStart, out XYZ nearEnd)
    {
        double s0 = PlanarMath.CrossZ(direction, wall.Start - origin);
        double s1 = PlanarMath.CrossZ(direction, wall.End - origin);
        double from = 0;
        double to = 1;
        if (Math.Abs(s1 - s0) > JoinTolerance)
        {
            double u0 = (-coverDistance - s0) / (s1 - s0);
            double u1 = (coverDistance - s0) / (s1 - s0);
            from = Math.Max(from, Math.Min(u0, u1));
            to = Math.Min(to, Math.Max(u0, u1));
        }
        else if (Math.Abs(s0) > coverDistance)
        {
            to = -1;
        }

        nearStart = wall.Start + ((wall.End - wall.Start) * from);
        nearEnd = wall.Start + ((wall.End - wall.Start) * to);
        return to > from;
    }

    // Sketch lines often split one straight facade; judge the run as a whole.
    private static List<(XYZ Start, XYZ End)> MergeCollinear(IReadOnlyList<(XYZ Start, XYZ End)> edges, double parallelSin)
    {
        var merged = new List<(XYZ Start, XYZ End)>();
        foreach ((XYZ start, XYZ end) in edges)
        {
            if (merged.Count > 0 && Continues(merged[^1], start, end))
            {
                merged[^1] = (merged[^1].Start, end);
                continue;
            }

            merged.Add((start, end));
        }

        if (merged.Count > 1 && Continues(merged[^1], merged[0].Start, merged[0].End))
        {
            merged[0] = (merged[^1].Start, merged[0].End);
            merged.RemoveAt(merged.Count - 1);
        }

        return merged;

        bool Continues((XYZ Start, XYZ End) previous, XYZ start, XYZ end)
        {
            XYZ a = previous.End - previous.Start;
            XYZ b = end - start;
            return previous.End.DistanceTo(start) <= JoinTolerance
                && a.GetLength() > JoinTolerance
                && b.GetLength() > JoinTolerance
                && a.DotProduct(b) > 0
                && Math.Abs(PlanarMath.CrossZ(a.Normalize(), b.Normalize())) <= parallelSin;
        }
    }
}

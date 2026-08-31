using Autodesk.Revit.DB;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services.TextLayout;

internal sealed class TextLayoutEngine(TextLayoutInput _input)
{
    private static readonly double _epsilonFt = UnitManager.MmToFoot(1);
    private static readonly int[] _rows = [2, -2, 4, -4, 6];
    private const int LeaderCells = 6;
    private const double LeaderStartHeights = 8;
    private const double LeaderStepHeights = 1.5;

    private readonly XYZ _along = Along(_input.Line);
    private readonly XYZ _perpendicular = Perpendicular(_input.Line);
    private readonly List<PlanSectionOutline> _boxes = [.. _input.Obstacles];
    private readonly List<PlanarSegment> _leaders = [.. _input.LeaderObstacles];
    private readonly TextLayoutDecision[] _decisions = new TextLayoutDecision[_input.Line.Segments.Count];

    internal IReadOnlyList<TextLayoutDecision> Run()
    {
        foreach (int index in SortedByAlong(_input.Line.Segments))
        {
            if (TryOnLine(index) || TryOnRows(index) || TryOnLeader(index))
            {
                continue;
            }

            _decisions[index] = Missed(index);
        }

        return _decisions;
    }

    private bool TryOnLine(int index)
    {
        TextLayoutSegment segment = _input.Line.Segments[index];
        double width = _input.TextWidths[index];
        double height = _input.Sizing.Height;
        return segment.Length >= width + (2 * _epsilonFt)
            && Try(index, 0, width, height, leader: false);
    }

    private bool TryOnRows(int index)
    {
        double width = _input.TextWidths[index];
        double height = _input.Sizing.Height;
        foreach (int row in _rows)
        {
            if (Try(index, row * height, width, height, leader: true))
            {
                return true;
            }
        }

        return false;
    }

    private bool TryOnLeader(int index)
    {
        double width = _input.TextWidths[index];
        double height = _input.Sizing.Height;
        for (int cell = 0; cell < LeaderCells; cell++)
        {
            double v = (LeaderStartHeights + (cell * LeaderStepHeights)) * height;
            if (Try(index, v, width, height, leader: true))
            {
                return true;
            }
        }

        return false;
    }

    private bool Try(int index, double v, double width, double height, bool leader)
    {
        XYZ origin = _input.Line.Segments[index].Center;
        XYZ position = origin + (_perpendicular * v);
        var outline = new TextOutline(position, _along, width, height);
        PlanSectionOutline box = outline.ToSection(_input.CutElevation);
        if (Hits(box) || (leader && LeaderCrosses(origin, position)))
        {
            return false;
        }

        _boxes.Add(box);
        if (leader)
        {
            _leaders.Add(new PlanarSegment(origin, position));
        }

        _decisions[index] = new TextLayoutDecision(index, true, position, outline, leader);
        return true;
    }

    private bool Hits(PlanSectionOutline candidate) => _boxes.Exists(candidate.Intersects);

    private bool LeaderCrosses(XYZ origin, XYZ position)
    {
        foreach (PlanarSegment existing in _leaders)
        {
            if (PlanarMath.SegmentsProperlyIntersect(
                origin, position, existing.Start, existing.End, 1e-9))
            {
                return true;
            }
        }

        return false;
    }

    private int[] SortedByAlong(IReadOnlyList<TextLayoutSegment> segments)
    {
        int[] order = new int[segments.Count];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        Array.Sort(order, (left, right) =>
        {
            int byU = segments[left].Center.DotProduct(_along)
                .CompareTo(segments[right].Center.DotProduct(_along));
            return byU != 0 ? byU : left.CompareTo(right);
        });
        return order;
    }

    private static TextLayoutDecision Missed(int index) =>
        new(index, false, XYZ.Zero, new TextOutline(XYZ.Zero, XYZ.BasisX, 0, 0), false);

    private static XYZ Along(TextLayoutLine line) =>
        line.Along.IsZeroLength()
            ? XYZ.BasisX
            : VectorHelper.CanonicalGridDirection(line.Along);

    private static XYZ Perpendicular(TextLayoutLine line)
    {
        XYZ along = Along(line);
        return line.Perpendicular.IsZeroLength()
            ? XYZ.BasisZ.CrossProduct(along)
            : line.Perpendicular.Normalize();
    }
}

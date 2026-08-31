using Autodesk.Revit.DB;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services.TextLayout;

internal sealed class TextLayoutEngine
{
    private static readonly double _epsilonFt = UnitManager.MmToFoot(1);
    private static readonly int[] _rows = [2, -2, 4, -4, 6];
    private const int LeaderCells = 6;
    private const double LeaderStartHeights = 8;
    private const double LeaderStepHeights = 1.5;

    private readonly TextLayoutInput _input;
    private readonly XYZ _along;
    private readonly XYZ _perpendicular;
    private readonly List<PlanSectionOutline> _boxes;
    private readonly List<PlanarSegment> _leaders;
    private readonly TextLayoutDecision[] _decisions;

    private TextLayoutEngine(TextLayoutInput input)
    {
        _input = input;
        _along = input.Line.Along.IsZeroLength()
            ? XYZ.BasisX
            : VectorHelper.CanonicalGridDirection(input.Line.Along);
        _perpendicular = input.Line.Perpendicular.IsZeroLength()
            ? XYZ.BasisZ.CrossProduct(_along)
            : input.Line.Perpendicular.Normalize();
        _boxes = [.. input.Obstacles];
        _leaders = [.. input.LeaderObstacles];
        _decisions = new TextLayoutDecision[input.Line.Segments.Count];
    }

    internal static IReadOnlyList<TextLayoutDecision> Run(TextLayoutInput input) =>
        new TextLayoutEngine(input).Run();

    private IReadOnlyList<TextLayoutDecision> Run()
    {
        IReadOnlyList<TextLayoutSegment> segments = _input.Line.Segments;
        int[] order = SortedByAlong(segments);
        for (int i = 0; i < order.Length; i++)
        {
            Place(order[i]);
        }

        return _decisions;
    }

    private void Place(int index)
    {
        TextLayoutSegment segment = _input.Line.Segments[index];
        double width = _input.TextWidths[index];
        double height = _input.Sizing.Height;

        if (segment.Length >= width + (2 * _epsilonFt) && Try(index, 0, width, height, leader: false))
        {
            return;
        }

        foreach (int row in _rows)
        {
            if (Try(index, row * height, width, height, leader: true))
            {
                return;
            }
        }

        for (int cell = 0; cell < LeaderCells; cell++)
        {
            double v = (LeaderStartHeights + (cell * LeaderStepHeights)) * height;
            if (Try(index, v, width, height, leader: true))
            {
                return;
            }
        }

        _decisions[index] = new TextLayoutDecision(
            index, false, XYZ.Zero, new TextOutline(XYZ.Zero, XYZ.BasisX, 0, 0), false);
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
}

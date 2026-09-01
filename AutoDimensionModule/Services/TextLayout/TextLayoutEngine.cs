using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services.TextLayout;

internal sealed class TextLayoutEngine(TextLayoutInput _input)
{
    private static readonly int[] _rows = [2, 4, -2, -4, 6];
    private const double LeaderStartHeights = 8;
    private const double LeaderStepHeights = 1.5;
    private const int LeaderCells = 6;

    private readonly IReadOnlyList<TextLayoutSegment> _segments = _input.Line.Segments;
    private readonly (XYZ Along, XYZ Perpendicular, double[] AlongU, double[] AlongShifts, int[] PlacementTiers) _g = Prep(_input);
    private readonly List<Outline> _boxes = [.. _input.Obstacles];
    private readonly List<PlanarSegment> _leaders = [.. _input.LeaderObstacles];
    private readonly TextLayoutDecision[] _decisions = new TextLayoutDecision[_input.Line.Segments.Count];

    internal IReadOnlyList<TextLayoutDecision> Run()
    {
        foreach (int index in SortedSegmentIndices())
        {
            _decisions[index] = PlaceSegment(index);
        }

        return _decisions;
    }

    private TextLayoutDecision PlaceSegment(int index)
    {
        if (_segments[index].Length > _input.GlyphMetrics.Width
            && TryLeaveDefault(index, out TextLayoutDecision decision))
        {
            return decision;
        }

        foreach (double offset in LeaderOffsets())
        {
            if (TryPlaceLeader(index, offset, out decision))
            {
                return decision;
            }
        }

        return Missed(index);
    }

    private IEnumerable<double> LeaderOffsets()
    {
        double height = _input.GlyphMetrics.Height;
        foreach (int row in _rows)
        {
            yield return row * height;
        }

        for (int cell = 0; cell < LeaderCells; cell++)
        {
            yield return (LeaderStartHeights + (cell * LeaderStepHeights)) * height;
        }
    }

    private bool TryLeaveDefault(int index, out TextLayoutDecision decision)
    {
        (XYZ segmentCenter, _, TextOutline outline, Outline box) = BuildCandidate(index, offset: 0);
        if (HasCollision(box))
        {
            decision = default;
            return false;
        }

        _boxes.Add(box);
        decision = new TextLayoutDecision(index, TextLayoutOutcome.LeaveDefault, segmentCenter, outline, false);
        return true;
    }

    private bool TryPlaceLeader(int index, double offset, out TextLayoutDecision decision)
    {
        (XYZ segmentCenter, XYZ anchor, TextOutline outline, Outline box) = BuildCandidate(index, offset);
        if (HasCollision(box) || LeaderCrosses(segmentCenter, anchor))
        {
            decision = default;
            return false;
        }

        _boxes.Add(box);
        _leaders.Add(new PlanarSegment(segmentCenter, anchor));
        decision = new TextLayoutDecision(index, TextLayoutOutcome.Placed, anchor, outline, true);
        return true;
    }

    private (XYZ SegmentCenter, XYZ Anchor, TextOutline Outline, Outline Box) BuildCandidate(int index, double offset)
    {
        XYZ segmentCenter = _segments[index].Center;
        XYZ anchor = segmentCenter
            + (_g.Along * _g.AlongShifts[index])
            + (_g.Perpendicular * offset);
        TextOutline outline = _input.GlyphMetrics.CreateProxyOutline(anchor, _g.Along);
        Outline box = outline.ToOutline(_input.CutElevation);
        return (segmentCenter, anchor, outline, box);
    }

    private bool HasCollision(Outline candidate) => _boxes.Exists(box => box.Intersects(candidate, 0));

    private bool LeaderCrosses(XYZ origin, XYZ anchor)
    {
        foreach (PlanarSegment existing in _leaders)
        {
            if (PlanarMath.SegmentsProperlyIntersect(origin, anchor, existing.Start, existing.End, 1e-5))
            {
                return true;
            }
        }

        return false;
    }

    private int[] SortedSegmentIndices()
    {
        int[] order = new int[_g.AlongU.Length];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        Array.Sort(order, (left, right) =>
        {
            int byTier = _g.PlacementTiers[left].CompareTo(_g.PlacementTiers[right]);
            if (byTier != 0)
            {
                return byTier;
            }

            int byU = _g.AlongU[left].CompareTo(_g.AlongU[right]);
            return byU != 0 ? byU : left.CompareTo(right);
        });

        return order;
    }

    private static TextLayoutDecision Missed(int index) =>
        new(index, TextLayoutOutcome.Missed, XYZ.Zero, new TextOutline(XYZ.Zero, XYZ.BasisX, 0, 0), false);

    private static (XYZ Along, XYZ Perpendicular, double[] AlongU, double[] AlongShifts, int[] PlacementTiers) Prep(TextLayoutInput input)
    {
        XYZ along = AlongAxis(input.Line);
        XYZ perpendicular = PerpendicularAxis(input.Line, along);
        (double[] alongU, double[] alongShifts, int[] placementTiers) =
            TextLayoutShortGroups.Plan(input.Line.Segments, along, input.GlyphMetrics.Width);
        return (along, perpendicular, alongU, alongShifts, placementTiers);
    }

    private static XYZ AlongAxis(TextLayoutLine line) =>
        line.Along.IsZeroLength() ? XYZ.BasisX : VectorHelper.CanonicalGridDirection(line.Along);

    private static XYZ PerpendicularAxis(TextLayoutLine line, XYZ along) =>
        line.Perpendicular.IsZeroLength()
            ? XYZ.BasisZ.CrossProduct(along)
            : line.Perpendicular.Normalize();
}

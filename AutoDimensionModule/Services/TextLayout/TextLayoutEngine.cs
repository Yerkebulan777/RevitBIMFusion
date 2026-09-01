using Autodesk.Revit.DB;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services.TextLayout;

internal sealed class TextLayoutEngine(TextLayoutInput _input)
{
    private static readonly double _epsilonFt = UnitManager.MmToFoot(1);
    private static readonly int[] _rows = [2, 4, -2, -4, 6];
    private const double LeaderStartHeights = 8;
    private const double LeaderStepHeights = 1.5;
    private const int LeaderCells = 6;

    private readonly XYZ _along = Along(_input.Line);
    private readonly XYZ _perpendicular = Perpendicular(_input.Line);
    private readonly List<Outline> _boxes = [.. _input.Obstacles];
    private readonly List<PlanarSegment> _leaders = [.. _input.LeaderObstacles];
    private readonly TextLayoutDecision[] _decisions = new TextLayoutDecision[_input.Line.Segments.Count];

    // First-fit: каждую цифру слева направо вдоль цепочки в первый свободный слот.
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
        double segmentLength = _input.Line.Segments[index].Length;

        foreach ((double offset, bool requiresLeader) in GetCandidates(segmentLength))
        {
            if (TryPlaceCandidate(index, offset, requiresLeader, out TextLayoutDecision decision))
            {
                return decision;
            }
        }

        return Missed(index);
    }

    private IEnumerable<(double Offset, bool RequiresLeader)> GetCandidates(double segmentLength)
    {
        double width = _input.Sizing.Width;
        double height = _input.Sizing.Height;

        // 1. На линии без выноски (если пролёт достаточно широкий)
        if (segmentLength >= width + (2 * _epsilonFt))
        {
            yield return (_input.Sizing.Clearance, false);
        }

        // 2. Ряды ±2h, ±4h, ±6h с выноской
        foreach (int row in _rows)
        {
            yield return (row * height, true);
        }

        // 3. Выносные ячейки 8h..15.5h (только +v, шаг 1.5h)
        for (int cell = 0; cell < LeaderCells; cell++)
        {
            yield return ((LeaderStartHeights + (cell * LeaderStepHeights)) * height, true);
        }
    }

    private bool TryPlaceCandidate(int index, double offset, bool requiresLeader, out TextLayoutDecision decision)
    {
        XYZ origin = _input.Line.Segments[index].Center;
        XYZ anchor = origin + (_perpendicular * offset);
        var outline = TextOutline.FromBottomCenter(anchor, _along, _input.Sizing.Width, _input.Sizing.Height, _perpendicular);
        var box = outline.ToOutline(_input.CutElevation);

        if (HasCollision(box) || (requiresLeader && LeaderCrosses(origin, anchor)))
        {
            decision = default;
            return false;
        }

        _boxes.Add(box);
        if (requiresLeader)
        {
            _leaders.Add(new PlanarSegment(origin, anchor));
        }

        decision = new TextLayoutDecision(index, true, anchor, outline, requiresLeader);
        return true;
    }

    // Кандидат пересекает занятый Outline (касание = коллизия).
    private bool HasCollision(Outline candidate) => _boxes.Exists(box => box.Intersects(candidate, 0));

    // Новая выноска пересекает уже стоящую выноску внутренностями.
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

    // Индексы пролётов слева направо вдоль линии, tie-breaker — исходный индекс.
    private int[] SortedSegmentIndices()
    {
        var segments = _input.Line.Segments;
        int[] order = new int[segments.Count];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        Array.Sort(order, (left, right) =>
        {
            double leftU = segments[left].Center.DotProduct(_along);
            double rightU = segments[right].Center.DotProduct(_along);
            int byU = leftU.CompareTo(rightU);
            return byU != 0 ? byU : left.CompareTo(right);
        });

        return order;
    }

    // Решение «нет места» для пролёта без свободного слота.
    private static TextLayoutDecision Missed(int index) =>
        new(index, false, XYZ.Zero, new TextOutline(XYZ.Zero, XYZ.BasisX, 0, 0), false);

    // Каноническое направление вдоль линии; BasisX при нулевой длине.
    private static XYZ Along(TextLayoutLine line) =>
        line.Along.IsZeroLength() ? XYZ.BasisX : VectorHelper.CanonicalGridDirection(line.Along);

    // Единичный перпендикуляр; запасной вариант — Z × along.
    private static XYZ Perpendicular(TextLayoutLine line)
    {
        XYZ along = Along(line);
        return line.Perpendicular.IsZeroLength()
            ? XYZ.BasisZ.CrossProduct(along)
            : line.Perpendicular.Normalize();
    }
}

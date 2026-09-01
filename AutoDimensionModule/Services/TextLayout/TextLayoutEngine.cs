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


    // First-fit: каждую цифру слева направо вдоль цепочки.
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

    // На линии без выноски, если пролёт достаточно широкий и центр свободен.
    private bool TryOnLine(int index)
    {
        TextLayoutSegment segment = _input.Line.Segments[index];
        double width = _input.Sizing.Width;
        double height = _input.Sizing.Height;
        double minLength = width + (2 * _epsilonFt);

        return segment.Length >= minLength
            && Try(index, _input.Sizing.Clearance, width, height, leader: false);
    }

    // Ряды ±2h, ±4h, ±6h с выноской; первый свободный.
    private bool TryOnRows(int index)
    {
        double width = _input.Sizing.Width;
        double height = _input.Sizing.Height;
        foreach (int row in _rows)
        {
            double offset = row * height;
            if (Try(index, offset, width, height, leader: true))
            {
                return true;
            }
        }

        return false;
    }

    // Шесть ячеек на +offset с выноской: 8h, шаг 1.5h.
    private bool TryOnLeader(int index)
    {
        double width = _input.Sizing.Width;
        double height = _input.Sizing.Height;

        for (int cell = 0; cell < LeaderCells; cell++)
        {
            double offset = (LeaderStartHeights + (cell * LeaderStepHeights)) * height;

            if (Try(index, offset, width, height, leader: true))
            {
                return true;
            }
        }

        return false;
    }

    private bool Try(int index, double offset, double width, double height, bool leader)
    {
        XYZ origin = _input.Line.Segments[index].Center;
        XYZ offsetVector = _perpendicular * offset;
        XYZ anchor = origin + offsetVector;
        var outline = TextOutline.FromBottomCenter(anchor, _along, width, height, _perpendicular);
        var box = outline.ToOutline(_input.CutElevation);

        if (HasIntersection(box) || (leader && LeaderCrosses(origin, anchor)))
        {
            return false;
        }

        _boxes.Add(box);

        if (leader)
        {
            _leaders.Add(new PlanarSegment(origin, anchor));
        }

        _decisions[index] = new TextLayoutDecision(index, true, anchor, outline, leader);

        return true;
    }

    // Кандидат пересекает занятый Outline (касание = коллизия).
    private bool HasIntersection(Outline candidate) => _boxes.Exists(box => box.Intersects(candidate, 0));

    // Новая выноска пересекает уже стоящую внутренностями.
    private bool LeaderCrosses(XYZ origin, XYZ position)
    {
        foreach (PlanarSegment existing in _leaders)
        {
            if (PlanarMath.SegmentsProperlyIntersect(origin, position, existing.Start, existing.End, 1e-5))
            {
                return true;
            }
        }

        return false;
    }

    // Индексы пролётов по координате вдоль линии, затем по исходному индексу.
    private int[] SortedByAlong(IReadOnlyList<TextLayoutSegment> segments)
    {
        int[] order = new int[segments.Count];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        Array.Sort(order, (left, right) =>
        {
            double leftAlong = segments[left].Center.DotProduct(_along);
            double rightAlong = segments[right].Center.DotProduct(_along);
            int byU = leftAlong.CompareTo(rightAlong);
            if (byU != 0)
            {
                return byU;
            }

            return left.CompareTo(right);
        });

        return order;
    }

    // Решение «нет места» для пролёта без свободного слота.
    private static TextLayoutDecision Missed(int index)
    {
        var emptyOutline = new TextOutline(XYZ.Zero, XYZ.BasisX, 0, 0);
        return new TextLayoutDecision(index, false, XYZ.Zero, emptyOutline, false);
    }

    // Каноническое направление вдоль линии; BasisX при нулевой длине.
    private static XYZ Along(TextLayoutLine line)
    {
        XYZ along = line.Along.IsZeroLength()
            ? XYZ.BasisX
            : VectorHelper.CanonicalGridDirection(line.Along);
        return along;
    }

    // Единичный перпендикуляр; запасной вариант — Z × along.
    private static XYZ Perpendicular(TextLayoutLine line)
    {
        XYZ along = Along(line);
        XYZ perpendicular = line.Perpendicular.IsZeroLength()
            ? XYZ.BasisZ.CrossProduct(along)
            : line.Perpendicular.Normalize();
        return perpendicular;
    }
}

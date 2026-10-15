using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class PairTextPacking
{
    internal readonly record struct Segment(LabelPoint Start, LabelPoint End, int DimLineId = 0);
    internal readonly record struct Frame(LabelPoint Along, LabelPoint Normal, double Offset);
    internal readonly record struct BufferSpace(double DepthFt, double HeightFt, Segment? Obstacle)
    {
        internal double GapFt => DepthFt - HeightFt;
    }

    internal readonly record struct Result(int Rows, double DensityRows, double WallBuffer)
    {
        internal BufferSpace Space { get; init; }
    }

    internal const double Tolerance = LabelLayoutConfig.GeometryTolerance;
    private const int PenaltyRows = 4;
    private readonly List<Segment> _packingBoundary = [];
    private readonly double[] _rowEnds = new double[LabelLayoutConfig.MaxRows];
    private double[] _starts = [];
    private double[] _ends = [];
    private int[] _firstRows = [];
    private int[] _packedRows = [];
    private int[] _edgeSteps = [];
    private int _textCount;
    private double _halfPitch;
    private BufferSpace _space;

    internal Result Evaluate(
        DimLine line,
        LabelMetrics metrics,
        IReadOnlyDictionary<ElementId, Segment[]> roomBoundaries,
        IReadOnlyList<Segment> fallback,
        IReadOnlyList<Segment> dimensionLines,
        IReadOnlyList<int> textCharacters)
    {
        // Одно место выноса должно подходить всем помещениям одновременно.
        _packingBoundary.Clear();
        bool hasBoundary = false;
        foreach (RoomRef room in line.Rooms)
        {
            if (roomBoundaries.TryGetValue(room.Id, out Segment[]? boundary))
            {
                hasBoundary = true;
                _packingBoundary.AddRange(boundary);
            }
        }

        if (!hasBoundary)
        {
            _packingBoundary.AddRange(fallback);
        }

        _packingBoundary.AddRange(dimensionLines);
        var frame = new Frame(
            new(line.Direction.X, line.Direction.Y),
            new(line.ShiftNormal.X, line.ShiftNormal.Y),
            line.PerpOffset);
        return Evaluate(line.ReferenceAlongFt, frame, metrics, _packingBoundary, textCharacters);
    }

    internal Result Evaluate(IReadOnlyList<double> sortedReferences, Frame frame, LabelMetrics metrics, IReadOnlyList<Segment> boundary, IReadOnlyList<int> textCharacters)
    {
        Result packing = Pack(sortedReferences, frame, metrics, textCharacters);
        double wallBuffer = WallBuffer(frame, metrics, boundary, packing.Rows);
        return packing with { WallBuffer = wallBuffer, Space = _space };
    }

    private Result Pack(IReadOnlyList<double> sortedReferences, Frame frame, LabelMetrics metrics, IReadOnlyList<int> textCharacters)
    {
        _textCount = 0;
        if (frame.Along.Length < Tolerance || frame.Normal.Length < Tolerance)
        {
            return default;
        }

        BuildIntervals(sortedReferences, metrics, textCharacters);
        int rows = PackRows();
        if (rows == 0)
        {
            return default;
        }

        // 1 ряд — 1, 3 ряда — 0 (линейно), ≥ 4 рядов — штраф -1.
        double density = rows < PenaltyRows ? 1 - (rows - 1) / (double)(PenaltyRows - 2) : -1;
        return new Result(rows, density, 0);
    }

    internal double WallBuffer(Frame frame, LabelMetrics metrics, IReadOnlyList<Segment> boundary, int rows)
    {
        _space = default;
        if (_textCount == 0 || rows == 0)
        {
            return 0;
        }

        double rowPitch = LabelLayoutConfig.DefaultRowPitch(metrics.Height);
        double minGap = UnitManager.MmToFoot(DimensionThresholds.PairWallBufferMinMm);
        double maxGap = UnitManager.MmToFoot(DimensionThresholds.PairWallBufferMaxMm);
        double gap = double.PositiveInfinity;
        double alongPitch = LabelLayoutConfig.DefaultAlongPitch(metrics.Height);
        for (int k = 0; k < _textCount; k++)
        {
            double height = metrics.TextOffset - metrics.BottomOffset + metrics.Height + _packedRows[k] * rowPitch;
            double limit = height + Math.Max(minGap, maxGap);
            int firstStep = Math.Abs(_edgeSteps[k]);
            int lastStep = firstStep == 0 ? 0 : LabelLayoutConfig.MaxAlongSteps;
            double firstShift = LabelLayoutConfig.AlongOffset(firstStep, metrics.Height, alongPitch);
            double best = double.NegativeInfinity;
            Segment? bestObstacle = null;
            for (int step = firstStep; step <= lastStep; step++)
            {
                double shift = LabelLayoutConfig.AlongOffset(step, metrics.Height, alongPitch);
                double delta = Math.Sign(_edgeSteps[k]) * (shift - firstShift);
                double start = _starts[k] + _halfPitch + delta;
                double end = _ends[k] - _halfPitch + delta;
                double current = double.PositiveInfinity;
                Segment? obstacle = null;
                for (int i = 0; i < boundary.Count; i++)
                {
                    double depth = Clearance(boundary[i], frame, start, end);
                    if (depth < current)
                    {
                        current = depth;
                        obstacle = boundary[i];
                    }
                }

                if (current > best)
                {
                    best = current;
                    bestObstacle = obstacle;
                }

                if (best >= limit)
                {
                    break;
                }
            }

            double textGap = best - height;
            if (k == 0 || textGap < gap)
            {
                gap = textGap;
                _space = new BufferSpace(best, height, bestObstacle);
            }
        }

        if (gap <= minGap)
        {
            return -1;
        }

        // ≤ min — -1, середина — 0, ≥ max — 1.
        return maxGap <= minGap ? 1 : 2 * DimLineScore.Ramp(gap, minGap, maxGap) - 1;
    }

    private void BuildIntervals(IReadOnlyList<double> references, LabelMetrics metrics, IReadOnlyList<int> textCharacters)
    {
        int segmentCount = references.Count - 1;
        int capacity = Math.Max(0, segmentCount);
        if (_starts.Length < capacity)
        {
            int doubledSize = _starts.Length * 2;
            int size = Math.Max(capacity, doubledSize);
            _starts = new double[size];
            _ends = new double[size];
            _firstRows = new int[size];
            _packedRows = new int[size];
            _edgeSteps = new int[size];
        }

        _textCount = 0;
        _halfPitch = LabelLayoutConfig.DefaultAlongPitch(metrics.Height) / 2;
        if (references.Count == 0)
        {
            return;
        }

        double left = references[0];
        for (int i = 1; i < references.Count; i++)
        {
            double right = references[i];
            if (right - left <= Tolerance)
            {
                continue;
            }

            var text = new VisibleText(textCharacters[i - 1], false);
            double width = LabelLayoutConfig.ReferenceWidth(metrics.Width, text, metrics.SidePad);
            double halfWidth = width / 2 + _halfPitch;
            double center = (left + right) / 2;
            bool shortText = right - left < width;
            int edgeStep = 0;
            if (shortText && (_textCount == 0 || right >= references[^1] - Tolerance))
            {
                double endGap = metrics.Height * LabelLayoutConfig.SegmentEndGapHeightFactor;
                double needed = (right - left + width) / 2 + endGap;
                double alongPitch = LabelLayoutConfig.DefaultAlongPitch(metrics.Height);
                for (int step = 1; step <= LabelLayoutConfig.MaxAlongSteps; step++)
                {
                    double shift = LabelLayoutConfig.AlongOffset(step, metrics.Height, alongPitch);
                    if (shift + Tolerance >= needed)
                    {
                        int sign = _textCount == 0 ? -1 : 1;
                        center += sign * shift;
                        edgeStep = sign * step;
                        break;
                    }
                }
            }

            double start = center - halfWidth;
            double end = center + halfWidth;
            InsertInterval(start, end, shortText && edgeStep == 0 ? 1 : 0, edgeStep);
            left = right;
        }
    }

    private void InsertInterval(double start, double end, int firstRow, int edgeStep)
    {
        int position = _textCount;
        while (position > 0 && _starts[position - 1] > start)
        {
            _starts[position] = _starts[position - 1];
            _ends[position] = _ends[position - 1];
            _firstRows[position] = _firstRows[position - 1];
            _edgeSteps[position] = _edgeSteps[position - 1];
            position--;
        }

        _starts[position] = start;
        _ends[position] = end;
        _firstRows[position] = firstRow;
        _edgeSteps[position] = edgeStep;
        _textCount++;
    }

    private int PackRows()
    {
        for (int row = 0; row < _rowEnds.Length; row++)
        {
            _rowEnds[row] = double.NegativeInfinity;
        }

        int rows = 0;
        for (int i = 0; i < _textCount; i++)
        {
            int row = _firstRows[i];
            while (row < _rowEnds.Length && _rowEnds[row] > _starts[i] + Tolerance)
            {
                row++;
            }

            _packedRows[i] = Math.Min(row, _rowEnds.Length - 1);
            rows = Math.Max(rows, row + 1);
            if (row < _rowEnds.Length)
            {
                _rowEnds[row] = _ends[i];
            }
        }

        return rows;
    }

    private static double Clearance(Segment segment, Frame frame, double min, double max)
    {
        double u1 = segment.Start.Dot(frame.Along);
        double u2 = segment.End.Dot(frame.Along);
        if (Math.Max(u1, u2) < min || Math.Min(u1, u2) > max)
        {
            return double.PositiveInfinity;
        }

        double from = 0;
        double to = 1;
        double du = u2 - u1;
        if (Math.Abs(du) > Tolerance)
        {
            double first = (min - u1) / du;
            double last = (max - u1) / du;
            double near = Math.Min(first, last);
            double far = Math.Max(first, last);
            from = Math.Max(0, near);
            to = Math.Min(1, far);
            if (from > to)
            {
                return double.PositiveInfinity;
            }
        }

        double v1 = segment.Start.Dot(frame.Normal) - frame.Offset;
        double v2 = segment.End.Dot(frame.Normal) - frame.Offset;
        double a = v1 + (v2 - v1) * from;
        double b = v1 + (v2 - v1) * to;
        // Своя грань позади оси не ограничивает запас по направлению сдвига.
        if (Math.Max(a, b) <= Tolerance)
        {
            return double.PositiveInfinity;
        }

        double nearestDistance = Math.Min(a, b);
        double gap = Math.Max(nearestDistance, 0);
        return gap;
    }
}

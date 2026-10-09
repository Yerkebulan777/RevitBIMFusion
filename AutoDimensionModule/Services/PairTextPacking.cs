using AutoDimensionModule.Core;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class PairTextPacking
{
    internal readonly record struct Segment(LabelPoint Start, LabelPoint End);
    internal readonly record struct Frame(LabelPoint Along, LabelPoint Normal, double Offset);
    internal readonly record struct Result(int Rows, double DensityRows, double WallBuffer);

    internal const double Tolerance = LabelLayoutConfig.GeometryTolerance;
    private readonly double[] _rowEnds = new double[LabelLayoutConfig.MaxRows];
    private double[] _starts = [];
    private double[] _ends = [];
    private double[] _stripStarts = [];
    private double[] _stripEnds = [];
    private int _textCount;
    private int _stripCount;
    private double _halfPitch;

    internal Result Evaluate(IReadOnlyList<double> sortedReferences, Frame frame, LabelMetrics metrics, IReadOnlyList<Segment> boundary, IReadOnlyList<int> textCharacters)
    {
        Result packing = Pack(sortedReferences, frame, metrics, textCharacters);
        double wallBuffer = WallBuffer(frame, metrics, boundary, packing.Rows);
        return packing with { WallBuffer = wallBuffer };
    }

    internal Result Pack(IReadOnlyList<double> sortedReferences, Frame frame, LabelMetrics metrics, IReadOnlyList<int> textCharacters)
    {
        _textCount = 0;
        _stripCount = 0;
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

        BuildStrips();
        int rowsBeyondFirst = rows - 1;
        int maxExtraRows = LabelLayoutConfig.MaxRows - 1;
        int extraRows = Math.Max(rowsBeyondFirst, 0);
        int cappedRows = Math.Min(extraRows, maxExtraRows);
        double density = 1 - cappedRows / (double)maxExtraRows;
        return new Result(rows, density, 0);
    }

    internal double WallBuffer(Frame frame, LabelMetrics metrics, IReadOnlyList<Segment> boundary, int rows)
    {
        if (_textCount == 0 || rows == 0)
        {
            return 0;
        }

        if (boundary.Count == 0)
        {
            return 1;
        }

        int cappedRows = Math.Min(rows, LabelLayoutConfig.MaxRows);
        double rowPitch = LabelLayoutConfig.DefaultRowPitch(metrics.Height);
        double height = metrics.TextOffset + cappedRows * rowPitch;
        double minGap = UnitManager.MmToFoot(DimensionThresholds.PairWallBufferMinMm);
        double maxGap = UnitManager.MmToFoot(DimensionThresholds.PairWallBufferMaxMm);
        double limit = height + Math.Max(minGap, maxGap);
        double clearance = double.PositiveInfinity;
        for (int i = 0; i < boundary.Count; i++)
        {
            for (int k = 0; k < _stripCount; k++)
            {
                double current = Clearance(boundary[i], frame, limit, k);
                clearance = Math.Min(clearance, current);
                if (clearance <= Tolerance)
                {
                    return 0;
                }
            }
        }

        double gap = clearance - height;
        if (gap <= minGap)
        {
            return 0;
        }

        double factor = maxGap <= minGap ? 1 : DimLineScore.Ramp(gap, minGap, maxGap);
        return factor;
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
            _stripStarts = new double[size];
            _stripEnds = new double[size];
        }

        _textCount = 0;
        _stripCount = 0;
        _halfPitch = LabelLayoutConfig.DefaultAlongPitch(metrics.Width) / 2;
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
            double width = LabelLayoutConfig.ReferenceWidth(metrics.Width, text, metrics.BottomOffset);
            double halfWidth = width / 2 + _halfPitch;
            double center = (left + right) / 2;
            double start = center - halfWidth;
            double end = center + halfWidth;
            InsertInterval(start, end);
            left = right;
        }
    }

    private void InsertInterval(double start, double end)
    {
        int position = _textCount;
        while (position > 0 && _starts[position - 1] > start)
        {
            _starts[position] = _starts[position - 1];
            _ends[position] = _ends[position - 1];
            position--;
        }

        _starts[position] = start;
        _ends[position] = end;
        _textCount++;
    }

    private void BuildStrips()
    {
        for (int i = 0; i < _textCount; i++)
        {
            double start = _starts[i] + _halfPitch;
            double end = _ends[i] - _halfPitch;
            if (_stripCount > 0 && start <= _stripEnds[_stripCount - 1] + Tolerance)
            {
                _stripEnds[_stripCount - 1] = Math.Max(_stripEnds[_stripCount - 1], end);
                continue;
            }

            _stripStarts[_stripCount] = start;
            _stripEnds[_stripCount] = end;
            _stripCount++;
        }
    }

    private int PackRows()
    {
        int rows = 0;
        for (int i = 0; i < _textCount; i++)
        {
            int row = 0;
            while (row < rows && _rowEnds[row] > _starts[i] + Tolerance)
            {
                row++;
            }

            if (row == rows)
            {
                if (rows == _rowEnds.Length)
                {
                    int overflowRows = rows + 1;
                    return overflowRows;
                }

                rows++;
            }

            _rowEnds[row] = _ends[i];
        }

        return rows;
    }

    private double Clearance(Segment segment, Frame frame, double limit, int strip)
    {
        double u1 = segment.Start.Dot(frame.Along);
        double u2 = segment.End.Dot(frame.Along);
        double min = _stripStarts[strip];
        double max = _stripEnds[strip];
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
        double clearance = gap <= limit ? gap : double.PositiveInfinity;
        return clearance;
    }
}

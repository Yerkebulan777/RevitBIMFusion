using AutoDimensionModule.Services.TextLayout;

namespace AutoDimensionModule.Services;

internal sealed class PairTextPacking
{
    internal readonly record struct Frame(LabelPoint Along, LabelPoint Normal, double Offset);

    internal readonly record struct Result(int Rows, double DensityRows);

    internal const double Tolerance = LabelLayoutConfig.GeometryTolerance;
    private readonly double[] _rowEnds = new double[LabelLayoutConfig.MaxRows];
    private double[] _starts = [];
    private double[] _ends = [];
    private int[] _firstRows = [];
    private int[] _packedRows = [];
    private int[] _edgeSteps = [];
    private int _textCount;
    private double _halfPitch;

    internal Result PackTextRows(IReadOnlyList<double> sortedReferences, Frame frame, LabelMetrics metrics, IReadOnlyList<int> textCharacters)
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

        double density = Math.Max(-1, 1 - (rows - 1) / 2.0);
        return new Result(rows, density);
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
        _halfPitch = LabelLayoutConfig.CalculateDefaultAlongPitch(metrics.Height) / 2;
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
            double width = LabelLayoutConfig.CalculateReferenceWidth(metrics.Width, text, metrics.SidePad);
            double halfWidth = width / 2 + _halfPitch;
            double center = (left + right) / 2;
            bool shortText = right - left < width;
            int edgeStep = 0;
            if (shortText && (_textCount == 0 || right >= references[^1] - Tolerance))
            {
                double endGap = metrics.Height * LabelLayoutConfig.SegmentEndGapHeightFactor;
                double needed = (right - left + width) / 2 + endGap;
                double alongPitch = LabelLayoutConfig.CalculateDefaultAlongPitch(metrics.Height);
                for (int step = 1; step <= LabelLayoutConfig.MaxAlongSteps; step++)
                {
                    double shift = LabelLayoutConfig.CalculateAlongOffset(step, metrics.Height, alongPitch);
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
}

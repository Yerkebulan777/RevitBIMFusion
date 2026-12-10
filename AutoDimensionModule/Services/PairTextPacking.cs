using AutoDimensionModule.Services.TextLayout;

namespace AutoDimensionModule.Services;

internal static class PairTextPacking
{
    internal readonly record struct Frame(LabelPoint Along, LabelPoint Normal, double Offset);

    internal readonly record struct Result(int Rows, double DensityRows);

    internal const double Tolerance = LabelLayoutConfig.GeometryTolerance;

    internal static Result PackTextRows(IReadOnlyList<double> sortedReferences, Frame frame, LabelMetrics metrics, IReadOnlyList<int> textCharacters)
    {
        if (frame.Along.Length < Tolerance || frame.Normal.Length < Tolerance)
        {
            return default;
        }

        List<(double Start, double End, int FirstRow, int EdgeStep)> intervals = BuildIntervals(sortedReferences, metrics, textCharacters);
        int rows = PackRows(intervals);
        if (rows == 0)
        {
            return default;
        }

        double density = Math.Max(-1, 1 - (rows - 1) / 2.0);
        return new Result(rows, density);
    }

    private static List<(double Start, double End, int FirstRow, int EdgeStep)> BuildIntervals(
        IReadOnlyList<double> references, LabelMetrics metrics, IReadOnlyList<int> textCharacters)
    {
        var intervals = new List<(double Start, double End, int FirstRow, int EdgeStep)>(references.Count);
        if (references.Count == 0)
        {
            return intervals;
        }

        double halfPitch = LabelLayoutConfig.CalculateDefaultAlongPitch(metrics.Height) / 2;
        int textCount = 0;
        double left = references[0];
        for (int i = 1; i < references.Count; i++)
        {
            double right = references[i];
            if (right - left <= Tolerance)
            {
                continue;
            }

            var text = new VisibleText(textCharacters[i - 1], false);
            double width = LabelLayoutConfig.CalculateReferenceWidth(metrics.Width, text);
            double halfWidth = width / 2 + halfPitch;
            double center = (left + right) / 2;
            bool shortText = right - left < width;
            int edgeStep = 0;
            if (shortText && (textCount == 0 || right >= references[^1] - Tolerance))
            {
                double endGap = metrics.Height * LabelLayoutConfig.SegmentEndGapHeightFactor;
                double needed = (right - left + width) / 2 + endGap;
                double alongPitch = LabelLayoutConfig.CalculateDefaultAlongPitch(metrics.Height);
                for (int step = 1; step <= LabelLayoutConfig.MaxAlongSteps; step++)
                {
                    double shift = LabelLayoutConfig.CalculateAlongOffset(step, width, alongPitch);
                    if (shift + Tolerance >= needed)
                    {
                        int sign = textCount == 0 ? -1 : 1;
                        center += sign * shift;
                        edgeStep = sign * step;
                        break;
                    }
                }
            }

            intervals.Add((center - halfWidth, center + halfWidth, shortText && edgeStep == 0 ? 1 : 0, edgeStep));
            textCount++;
            left = right;
        }

        // Stable on purpose: equal starts keep the along order, the row assignment depends on it.
        return [.. intervals.OrderBy(static interval => interval.Start)];
    }

    private static int PackRows(List<(double Start, double End, int FirstRow, int EdgeStep)> intervals)
    {
        var rowEnds = new double[LabelLayoutConfig.MaxRows];
        for (int row = 0; row < rowEnds.Length; row++)
        {
            rowEnds[row] = double.NegativeInfinity;
        }
        int rows = 0;
        for (int i = 0; i < intervals.Count; i++)
        {
            (double start, double end, int firstRow, _) = intervals[i];
            int row = firstRow;
            while (row < rowEnds.Length && rowEnds[row] > start + Tolerance)
            {
                row++;
            }

            rows = Math.Max(rows, row + 1);
            if (row < rowEnds.Length)
            {
                rowEnds[row] = end;
            }
        }

        return rows;
    }
}

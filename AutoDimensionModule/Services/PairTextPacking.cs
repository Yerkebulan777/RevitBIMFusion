using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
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
    private Frame _frame;
    private LabelMetrics _metrics;
    private List<DepthSpan> _depthSpans = [];
    private List<DepthSpan> _nextDepthSpans = [];

    private readonly record struct DepthBand(double Min, double Max, double TextMin, double TextMax, double OpenDepth);
    private readonly record struct DepthSpan(double Min, double Max, double Start, double End, Segment? Obstacle)
    {
        internal double At(double along) => double.IsPositiveInfinity(Start) ? Start : Start + (End - Start) * (along - Min) / (Max - Min);
    }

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
        _frame = frame;
        _metrics = metrics;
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

        // 1 ряд — 1, 2 — 0,5, 3 — 0, 4 — −0,5, ≥ 5 — −1.
        double density = Math.Max(-1, 1 - (rows - 1) / 2.0);
        return new Result(rows, density, 0);
    }

    // f пары: запас готовой цепочки против худшего из родителей с подписями, в целых мм.
    // Больше — 1, столько же — 0, меньше — коэффициент рядов готовой цепочки (t).
    internal static double MarginShare(Result joined, Result left, Result right)
    {
        if (GapMm(joined) is not double gap || (left.Rows == 0 && right.Rows == 0))
        {
            return 0;
        }

        double baseline = Math.Min(GapMm(left) ?? double.PositiveInfinity, GapMm(right) ?? double.PositiveInfinity);

        int change = gap.CompareTo(baseline);
        return change > 0 ? 1 : change == 0 ? 0 : joined.DensityRows;
    }

    // Нет подписей — запаса нет. Запас ограничен тем же пределом, что глубина участка: нет препятствий и дальняя стена равны.
    private static double? GapMm(Result result)
    {
        if (result.Rows == 0)
        {
            return null;
        }

        double capMm = Math.Max(DimensionThresholds.PairWallBufferMaxMm, DimensionThresholds.PairWallBufferMinMm);
        return double.IsPositiveInfinity(result.Space.DepthFt) ? capMm : Math.Min(capMm, UnitManager.FootToWholeMm(result.Space.GapFt));
    }

    // Рамки подписей по рядам и полоса средней глубины до препятствий — последнего Evaluate. Для слоя 14 Analysis.
    internal LabelQuad[] Forecast()
    {
        if (_textCount == 0)
        {
            return [];
        }

        double rowPitch = LabelLayoutConfig.DefaultRowPitch(_metrics.Height);
        var quads = new List<LabelQuad>(_textCount + 1);
        double min = double.PositiveInfinity;
        double max = double.NegativeInfinity;
        for (int k = 0; k < _textCount; k++)
        {
            double start = _starts[k] + _halfPitch;
            double end = _ends[k] - _halfPitch;
            double top = _metrics.TextOffset - _metrics.BottomOffset + _metrics.Height + _packedRows[k] * rowPitch;
            quads.Add(Quad(start, end, top - _metrics.Height, top));
            min = Math.Min(min, start);
            max = Math.Max(max, end);
        }

        if (!double.IsPositiveInfinity(_space.DepthFt) && _space.DepthFt > Tolerance)
        {
            quads.Add(Quad(min, max, 0, _space.DepthFt));
        }

        return [.. quads];

        // along — в мировой проекции на Along; depth — от оси по Normal.
        LabelQuad Quad(double alongStart, double alongEnd, double depthLow, double depthHigh)
        {
            double offset = _frame.Offset + (depthLow + depthHigh) / 2;
            LabelPoint center = _frame.Along * ((alongStart + alongEnd) / 2) + _frame.Normal * offset;
            return new LabelQuad(center, _frame.Along, (alongEnd - alongStart) / 2, (depthHigh - depthLow) / 2);
        }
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
        double width = 0;
        double depthSum = 0;
        double heightSum = 0;
        double worstGap = double.PositiveInfinity;
        Segment? nearest = null;
        double alongPitch = LabelLayoutConfig.DefaultAlongPitch(metrics.Height);
        for (int k = 0; k < _textCount; k++)
        {
            double height = metrics.TextOffset - metrics.BottomOffset + metrics.Height + _packedRows[k] * rowPitch;
            double limit = height + (maxGap > minGap ? maxGap : minGap + Tolerance);
            int firstStep = Math.Abs(_edgeSteps[k]);
            int lastStep = firstStep == 0 ? 0 : LabelLayoutConfig.MaxAlongSteps;
            double firstShift = LabelLayoutConfig.AlongOffset(firstStep, metrics.Height, alongPitch);
            double best = double.NegativeInfinity;
            Segment? bestObstacle = null;
            double textStart = _starts[k] + _halfPitch;
            double textEnd = _ends[k] - _halfPitch;
            double start = k == 0 ? textStart : Math.Min(textStart, (_ends[k - 1] + _starts[k]) / 2);
            double end = k + 1 == _textCount ? textEnd : Math.Max(textEnd, (_ends[k] + _starts[k + 1]) / 2);
            for (int step = firstStep; step <= lastStep; step++)
            {
                double shift = LabelLayoutConfig.AlongOffset(step, metrics.Height, alongPitch);
                double delta = Math.Sign(_edgeSteps[k]) * (shift - firstShift);
                var band = new DepthBand(start + delta, end + delta, textStart + delta, textEnd + delta, limit);
                (double current, Segment? obstacle) = Clearance(boundary, frame, band);

                if (current > best)
                {
                    best = current;
                    bestObstacle = obstacle;
                }

                if (double.IsPositiveInfinity(best))
                {
                    break;
                }
            }

            double bandWidth = end - start;
            width += bandWidth;
            depthSum += bandWidth * (double.IsPositiveInfinity(best) ? limit : best);
            heightSum += bandWidth * height;
            if (bestObstacle is not null && best - height < worstGap)
            {
                worstGap = best - height;
                nearest = bestObstacle;
            }
        }

        _space = new BufferSpace(nearest is null ? double.PositiveInfinity : depthSum / width, heightSum / width, nearest);
        double gap = _space.GapFt;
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

    private (double Depth, Segment? Obstacle) Clearance(IReadOnlyList<Segment> boundary, Frame frame, DepthBand band)
    {
        _depthSpans.Clear();
        _depthSpans.Add(new(band.Min, band.Max, double.PositiveInfinity, double.PositiveInfinity, null));
        double perpendicularSlope = Math.Tan(VectorHelper.ParallelAngle);
        for (int i = 0; i < boundary.Count; i++)
        {
            Segment segment = boundary[i];
            double u1 = segment.Start.Dot(frame.Along);
            double u2 = segment.End.Dot(frame.Along);
            double v1 = segment.Start.Dot(frame.Normal) - frame.Offset;
            double v2 = segment.End.Dot(frame.Normal) - frame.Offset;
            if (Math.Max(v1, v2) <= Tolerance || Math.Max(u1, u2) < band.Min || Math.Min(u1, u2) > band.Max)
            {
                continue;
            }

            if (Math.Abs(u2 - u1) <= Tolerance + Math.Abs(v2 - v1) * perpendicularSlope)
            {
                // Перегородка, пересекающая сам текст, занимает его полосу, а не промежуток между подписями.
                if (Math.Max(u1, u2) >= band.TextMin && Math.Min(u1, u2) <= band.TextMax)
                {
                    double depth = Math.Max(0, Math.Min(v1, v2));
                    Overlay(new(band.TextMin, band.TextMax, depth, depth, segment));
                }

                continue;
            }

            if (u1 > u2)
            {
                (u1, u2) = (u2, u1);
                (v1, v2) = (v2, v1);
            }

            double start = Math.Max(band.Min, u1);
            double end = Math.Min(band.Max, u2);
            double slope = (v2 - v1) / (u2 - u1);
            if (v1 < 0 && v2 > 0)
            {
                start = Math.Max(start, u1 - v1 / slope);
            }
            else if (v2 < 0 && v1 > 0)
            {
                end = Math.Min(end, u1 - v1 / slope);
            }

            if (end - start > Tolerance)
            {
                Overlay(new(start, end, Math.Max(0, v1 + slope * (start - u1)), Math.Max(0, v1 + slope * (end - u1)), segment));
            }
        }

        double area = 0;
        double nearest = double.PositiveInfinity;
        Segment? obstacle = null;
        foreach (DepthSpan span in _depthSpans)
        {
            double depth = (span.Start + span.End) / 2;
            double limitedDepth = Math.Min(depth, band.OpenDepth);
            double low = Math.Min(span.Start, span.End);
            double high = Math.Max(span.Start, span.End);
            if (low < band.OpenDepth && high > band.OpenDepth)
            {
                double belowLimit = band.OpenDepth - low;
                limitedDepth = band.OpenDepth - belowLimit * belowLimit / (2 * (high - low));
            }

            area += (span.Max - span.Min) * limitedDepth;
            if (depth < nearest)
            {
                nearest = depth;
                obstacle = span.Obstacle;
            }
        }

        return (obstacle is null ? double.PositiveInfinity : area / (band.Max - band.Min), obstacle);
    }

    private void Overlay(DepthSpan incoming)
    {
        _nextDepthSpans.Clear();
        foreach (DepthSpan span in _depthSpans)
        {
            double start = Math.Max(span.Min, incoming.Min);
            double end = Math.Min(span.Max, incoming.Max);
            if (end <= start)
            {
                _nextDepthSpans.Add(span);
                continue;
            }

            double from = span.At(start) - incoming.At(start);
            double to = span.At(end) - incoming.At(end);
            if (from <= 0 && to <= 0)
            {
                _nextDepthSpans.Add(span);
                continue;
            }

            if (span.Min < start)
            {
                _nextDepthSpans.Add(span with { Max = start, End = span.At(start) });
            }

            if (double.IsPositiveInfinity(from) || from * to >= 0)
            {
                DepthSpan chosen = from + to >= 0 ? incoming : span;
                _nextDepthSpans.Add(new(start, end, chosen.At(start), chosen.At(end), chosen.Obstacle));
            }
            else
            {
                double cross = start + (end - start) * from / (from - to);
                DepthSpan first = from > 0 ? incoming : span;
                DepthSpan last = to > 0 ? incoming : span;
                _nextDepthSpans.Add(new(start, cross, first.At(start), first.At(cross), first.Obstacle));
                _nextDepthSpans.Add(new(cross, end, last.At(cross), last.At(end), last.Obstacle));
            }

            if (span.Max > end)
            {
                _nextDepthSpans.Add(span with { Min = end, Start = span.At(end) });
            }
        }

        (_depthSpans, _nextDepthSpans) = (_nextDepthSpans, _depthSpans);
    }
}

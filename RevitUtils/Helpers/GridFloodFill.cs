using Autodesk.Revit.DB;
using GeometryUtils;

namespace RevitUtils.Helpers;

public sealed class GridFloodFill
{
    private const double TraversalEpsilon = 1e-9;
    private const byte Free = 0;
    private const byte Occupied = 1;
    private const byte Outside = 2;

    private readonly double _invCell;
    private readonly double _originX;
    private readonly double _originY;
    private readonly byte[] _cells;

    private GridFloodFill(double originX, double originY, double cellSizeFt, int cols, int rows)
    {
        _originX = originX;
        _originY = originY;
        _invCell = 1.0 / cellSizeFt;
        Cols = cols;
        Rows = rows;
        _cells = new byte[cols * rows];
    }

    public static GridFloodFill Build(XYZ min, XYZ max, double cellSizeFt, double marginFt)
    {
        double ox = min.X - marginFt;
        double oy = min.Y - marginFt;
        double mx = max.X + marginFt;
        double my = max.Y + marginFt;

        int cols = Math.Max(1, (int)Math.Ceiling((mx - ox) * (1.0 / cellSizeFt)) + 1);
        int rows = Math.Max(1, (int)Math.Ceiling((my - oy) * (1.0 / cellSizeFt)) + 1);

        return new GridFloodFill(ox, oy, cellSizeFt, cols, rows);
    }

    public int Cols { get; }
    public int Rows { get; }
    public double CellSize => 1.0 / _invCell;

    /// <summary>Минимум — целая ячейка: пол-ячейки течёт на диагонали при 4-связном flood.</summary>
    public double StampHalfWidth(double halfWidthFt) => Math.Max(halfWidthFt, CellSize);

    private (int I, int J) Snap(double x, double y) => (
        (int)Math.Floor((x - _originX) * _invCell),
        (int)Math.Floor((y - _originY) * _invCell));

    public void MarkRectOccupied(XYZ segStart, XYZ segEnd, double halfWidthFt)
    {
        double halfWidth = StampHalfWidth(halfWidthFt);
        double halfWidthSq = halfWidth * halfWidth;

        double dx = segEnd.X - segStart.X;
        double dy = segEnd.Y - segStart.Y;
        double lenSq = (dx * dx) + (dy * dy);

        if (lenSq < 1e-18)
        {
            MarkCapsuleAabb(
                segStart.X - halfWidth,
                segStart.Y - halfWidth,
                segStart.X + halfWidth,
                segStart.Y + halfWidth,
                halfWidthSq,
                segStart.X,
                segStart.Y,
                0,
                0,
                lenSq);
            return;
        }

        if (Math.Abs(dy) < 1e-12)
        {
            MarkHorizontalCapsule(segStart.X, segEnd.X, segStart.Y, halfWidth, halfWidthSq);
            return;
        }

        if (Math.Abs(dx) < 1e-12)
        {
            MarkVerticalCapsule(segStart.Y, segEnd.Y, segStart.X, halfWidth, halfWidthSq);
            return;
        }

        MarkCapsuleAabb(
            Math.Min(segStart.X, segEnd.X) - halfWidth,
            Math.Min(segStart.Y, segEnd.Y) - halfWidth,
            Math.Max(segStart.X, segEnd.X) + halfWidth,
            Math.Max(segStart.Y, segEnd.Y) + halfWidth,
            halfWidthSq,
            segStart.X,
            segStart.Y,
            dx,
            dy,
            lenSq);
    }

    /// <summary>
    /// Заполненный прямоугольник [min, max] (тело колонны по BBox). Z игнорируется (план 2D).
    /// </summary>
    public void MarkFilledRect(XYZ min, XYZ max)
    {
        (int i0, int j0) = Snap(min.X, min.Y);
        (int i1, int j1) = Snap(max.X, max.Y);
        int cols = Cols;
        int iMin = Math.Max(0, i0);
        int iMax = Math.Min(Cols - 1, i1);
        int jMin = Math.Max(0, j0);
        int jMax = Math.Min(Rows - 1, j1);

        for (int j = jMin; j <= jMax; j++)
        {
            int rowBase = j * cols;
            for (int i = iMin; i <= iMax; i++)
            {
                _cells[i + rowBase] = Occupied;
            }
        }
    }

    private void MarkHorizontalCapsule(double xA, double xB, double y0, double halfWidth, double halfWidthSq)
    {
        double xLo = Math.Min(xA, xB);
        double xHi = Math.Max(xA, xB);
        double dx = xHi - xLo;
        double lenSq = dx * dx;

        (int i0, int j0) = Snap(xLo - halfWidth, y0 - halfWidth);
        (int i1, int j1) = Snap(xHi + halfWidth, y0 + halfWidth);

        double cellSize = CellSize;
        int cols = Cols;
        int iMin = Math.Max(0, i0);
        int iMax = Math.Min(Cols - 1, i1);
        int jMin = Math.Max(0, j0);
        int jMax = Math.Min(Rows - 1, j1);

        for (int i = iMin; i <= iMax; i++)
        {
            double cx = _originX + ((i + 0.5) * cellSize);
            bool inXSpan = cx >= xLo && cx <= xHi;

            for (int j = jMin; j <= jMax; j++)
            {
                int index = i + (j * cols);
                if (_cells[index] != Free)
                {
                    continue;
                }

                double cy = _originY + ((j + 0.5) * cellSize);
                if (inXSpan && Math.Abs(cy - y0) <= halfWidth)
                {
                    _cells[index] = Occupied;
                    continue;
                }

                if (DistancePointToSegmentSq(cx, cy, xLo, y0, dx, 0, lenSq) <= halfWidthSq)
                {
                    _cells[index] = Occupied;
                }
            }
        }
    }

    private void MarkVerticalCapsule(double yA, double yB, double x0, double halfWidth, double halfWidthSq)
    {
        double yLo = Math.Min(yA, yB);
        double yHi = Math.Max(yA, yB);
        double dy = yHi - yLo;
        double lenSq = dy * dy;

        (int i0, int j0) = Snap(x0 - halfWidth, yLo - halfWidth);
        (int i1, int j1) = Snap(x0 + halfWidth, yHi + halfWidth);

        double cellSize = CellSize;
        int cols = Cols;
        int iMin = Math.Max(0, i0);
        int iMax = Math.Min(Cols - 1, i1);
        int jMin = Math.Max(0, j0);
        int jMax = Math.Min(Rows - 1, j1);

        for (int j = jMin; j <= jMax; j++)
        {
            double cy = _originY + ((j + 0.5) * cellSize);
            bool inYSpan = cy >= yLo && cy <= yHi;

            for (int i = iMin; i <= iMax; i++)
            {
                int index = i + (j * cols);
                if (_cells[index] != Free)
                {
                    continue;
                }

                double cx = _originX + ((i + 0.5) * cellSize);
                if (inYSpan && Math.Abs(cx - x0) <= halfWidth)
                {
                    _cells[index] = Occupied;
                    continue;
                }

                if (DistancePointToSegmentSq(cx, cy, x0, yLo, 0, dy, lenSq) <= halfWidthSq)
                {
                    _cells[index] = Occupied;
                }
            }
        }
    }

    private void MarkCapsuleAabb(
        double minX,
        double minY,
        double maxX,
        double maxY,
        double halfWidthSq,
        double ax,
        double ay,
        double dx,
        double dy,
        double lenSq)
    {
        (int i0, int j0) = Snap(minX, minY);
        (int i1, int j1) = Snap(maxX, maxY);

        double cellSize = CellSize;
        int cols = Cols;
        int iMin = Math.Max(0, i0);
        int iMax = Math.Min(Cols - 1, i1);
        int jMin = Math.Max(0, j0);
        int jMax = Math.Min(Rows - 1, j1);

        for (int i = iMin; i <= iMax; i++)
        {
            double cx = _originX + ((i + 0.5) * cellSize);
            for (int j = jMin; j <= jMax; j++)
            {
                int index = i + (j * cols);
                if (_cells[index] != Free)
                {
                    continue;
                }

                double cy = _originY + ((j + 0.5) * cellSize);
                if (DistancePointToSegmentSq(cx, cy, ax, ay, dx, dy, lenSq) <= halfWidthSq)
                {
                    _cells[index] = Occupied;
                }
            }
        }
    }

    private static double DistancePointToSegmentSq(double px, double py, double ax, double ay, double dx, double dy, double lenSq)
    {
        if (lenSq < 1e-18)
        {
            double ex0 = px - ax, ey0 = py - ay;
            return (ex0 * ex0) + (ey0 * ey0);
        }

        double t = Math.Max(0.0, Math.Min(1.0, (((px - ax) * dx) + ((py - ay) * dy)) / lenSq));
        double ex = px - (ax + (t * dx));
        double ey = py - (ay + (t * dy));
        return (ex * ex) + (ey * ey);
    }

    public void RunFloodFill()
    {
        int cols = Cols;
        int rows = Rows;
        var queue = new Queue<int>(Math.Max(16, (cols + rows) * 2));

        for (int i = 0; i < cols; i++)
        {
            EnqueueIfFree(queue, i, 0, cols);
            EnqueueIfFree(queue, i, rows - 1, cols);
        }

        for (int j = 0; j < rows; j++)
        {
            EnqueueIfFree(queue, 0, j, cols);
            EnqueueIfFree(queue, cols - 1, j, cols);
        }

        while (queue.Count > 0)
        {
            int index = queue.Dequeue();
            int i = index % cols;
            int j = index / cols;

            EnqueueIfFree(queue, i + 1, j, cols);
            EnqueueIfFree(queue, i - 1, j, cols);
            EnqueueIfFree(queue, i, j + 1, cols);
            EnqueueIfFree(queue, i, j - 1, cols);
        }
    }

    /// <summary>Счётчики ячеек после flood: Outside / Free (незалитое «внутри») / Occupied / всего.</summary>
    public (int Outside, int Free, int Occupied, int Total) CountCellStates()
    {
        int outside = 0;
        int free = 0;
        int occupied = 0;

        for (int index = 0; index < _cells.Length; index++)
        {
            switch (_cells[index])
            {
                case Outside:
                    outside++;
                    break;
                case Free:
                    free++;
                    break;
                default:
                    occupied++;
                    break;
            }
        }

        return (outside, free, occupied, _cells.Length);
    }

    private void EnqueueIfFree(Queue<int> queue, int i, int j, int cols)
    {
        if (i < 0 || j < 0 || i >= Cols || j >= Rows)
        {
            return;
        }

        int index = i + (j * cols);
        if (_cells[index] != Free)
        {
            return;
        }

        _cells[index] = Outside;
        queue.Enqueue(index);
    }

    /// <summary>Отступ пробы от оси: раздутый штамп + ячейка, чтобы центр пробной ячейки вышел из собственного штампа.</summary>
    public double ProbeOffset(double halfWidthFt) => StampHalfWidth(halfWidthFt) + CellSize;

    /// <summary>Проверяет, связана ли хотя бы одна сторона сегмента с наружной областью.</summary>
    public bool IsSegmentOutside(XYZ start, XYZ end, double halfWidthFt)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        double lengthSq = (dx * dx) + (dy * dy);

        if (lengthSq < 1e-18)
        {
            double offset = ProbeOffset(halfWidthFt);
            return IsOutside(start.X + offset, start.Y)
                || IsOutside(start.X - offset, start.Y)
                || IsOutside(start.X, start.Y + offset)
                || IsOutside(start.X, start.Y - offset);
        }

        (double plus, double minus) = MeasureOutsideLength(start, end, halfWidthFt);
        return plus > 0 || minus > 0;
    }

    /// <summary>Длина сегмента, смотрящая наружу, отдельно по левой и правой стороне.</summary>
    public (double Plus, double Minus) MeasureOutsideLength(XYZ start, XYZ end, double halfWidthFt)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        double lengthSq = (dx * dx) + (dy * dy);

        if (lengthSq < 1e-18)
        {
            return (0, 0);
        }

        double length = Math.Sqrt(lengthSq);
        XYZ side = new(-dy / length, dx / length, 0);
        (int plus, int minus, int samples) = CountOutsideSamples(start, end, halfWidthFt, side, length);
        double perSample = length / samples;
        return (plus * perSample, minus * perSample);
    }

    /// <summary>
    /// Участки оси [From, To] параметра вдоль неё, на которых сторона <paramref name="sideSign"/>
    /// (+1 = plus/лево, −1 = minus/право, 0 = любая сторона / union) выходит в наружную область.
    /// Тот же дискретный обход проб, что <see cref="MeasureOutsideLength"/> (cell-шаг, <see cref="ProbeOffset"/>),
    /// но вместо скалярной суммы возвращает интервалы — чтобы контур получал не полную ось стены
    /// (которая может пересекать здание), а только её наружные подсегменты.
    /// </summary>
    public IReadOnlyList<(double From, double To)> OutsideIntervals(
        XYZ start,
        XYZ end,
        double halfWidthFt,
        int sideSign)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        double lengthSq = (dx * dx) + (dy * dy);

        if (lengthSq < 1e-18)
        {
            return [];
        }

        double length = Math.Sqrt(lengthSq);
        XYZ side = new(-dy / length, dx / length, 0);
        int samples = Math.Max(1, (int)(length / CellSize));
        double offset = ProbeOffset(halfWidthFt);
        XYZ delta = side * offset;
        XYZ segment = end - start;
        bool checkPlus = sideSign >= 0;
        bool checkMinus = sideSign <= 0;
        bool[] outside = new bool[samples];

        for (int index = 0; index < samples; index++)
        {
            XYZ point = start + (segment * ((index + 0.5) / samples));

            if ((checkPlus && IsOutside(point.X + delta.X, point.Y + delta.Y))
                || (checkMinus && IsOutside(point.X - delta.X, point.Y - delta.Y)))
            {
                outside[index] = true;
            }
        }

        return OutsideIntervalMerge.FromRuns(outside, length);
    }

    /// <summary>Голосование за сторону «снаружи» для стены; не-прямая ось → 0 (fallback у вызывающего).</summary>
    public int VoteOutsideSide(Wall wall, XYZ side) =>
        wall.Location is LocationCurve { Curve: Line axis }
            ? VoteOutsideSide(axis, wall.Width * 0.5, side)
            : 0;

    /// <summary>Голосование за сторону «снаружи»: +1 за пробу вдоль side, попавшую наружу, −1 за противоположную, 0 — обе стороны внутри.</summary>
    private int VoteOutsideSide(Line axis, double halfWidthFt, XYZ side)
    {
        (int plus, int minus, int _) = CountOutsideSamples(
            axis.GetEndPoint(0),
            axis.GetEndPoint(1),
            halfWidthFt,
            side,
            axis.Length);
        return plus - minus;
    }

    private (int Plus, int Minus, int Samples) CountOutsideSamples(
        XYZ start,
        XYZ end,
        double halfWidthFt,
        XYZ side,
        double samplingLength)
    {
        XYZ segment = end - start;
        int samples = Math.Max(1, (int)(samplingLength / CellSize));
        double offset = ProbeOffset(halfWidthFt);
        XYZ delta = side * offset;
        int plus = 0;
        int minus = 0;

        for (int index = 0; index < samples; index++)
        {
            XYZ point = start + (segment * ((index + 0.5) / samples));

            if (IsOutside(point.X + delta.X, point.Y + delta.Y))
            {
                plus++;
            }

            if (IsOutside(point.X - delta.X, point.Y - delta.Y))
            {
                minus++;
            }
        }

        return (plus, minus, samples);
    }

    public bool IsOutside(double x, double y)
    {
        (int i, int j) = Snap(x, y);
        return i >= 0 && j >= 0 && i < Cols && j < Rows && _cells[i + (j * Cols)] == Outside;
    }

    /// <summary>Проверяет все ячейки, пересечённые отрезком; область за границей сетки считается наружной.</summary>
    public bool IsOutsideSegment(XYZ start, XYZ end)
    {
        double startX = (start.X - _originX) * _invCell;
        double startY = (start.Y - _originY) * _invCell;
        double endX = (end.X - _originX) * _invCell;
        double endY = (end.Y - _originY) * _invCell;
        int i = (int)Math.Floor(startX);
        int j = (int)Math.Floor(startY);
        int endI = (int)Math.Floor(endX);
        int endJ = (int)Math.Floor(endY);
        double deltaX = endX - startX;
        double deltaY = endY - startY;
        bool verticalBoundary = Math.Abs(deltaX) <= TraversalEpsilon
            && Math.Abs(startX - Math.Round(startX)) <= TraversalEpsilon;
        bool horizontalBoundary = Math.Abs(deltaY) <= TraversalEpsilon
            && Math.Abs(startY - Math.Round(startY)) <= TraversalEpsilon;

        if (!IsOutsideTraversalCell(i, j, verticalBoundary, horizontalBoundary))
        {
            return false;
        }

        int stepX = Math.Sign(deltaX);
        int stepY = Math.Sign(deltaY);
        double tDeltaX = stepX == 0 ? double.PositiveInfinity : 1.0 / Math.Abs(deltaX);
        double tDeltaY = stepY == 0 ? double.PositiveInfinity : 1.0 / Math.Abs(deltaY);
        double tMaxX = stepX == 0
            ? double.PositiveInfinity
            : stepX > 0 ? (i + 1 - startX) * tDeltaX : (startX - i) * tDeltaX;
        double tMaxY = stepY == 0
            ? double.PositiveInfinity
            : stepY > 0 ? (j + 1 - startY) * tDeltaY : (startY - j) * tDeltaY;

        while (i != endI || j != endJ)
        {
            if (j == endJ || (i != endI && tMaxX < tMaxY - TraversalEpsilon))
            {
                i += stepX;
                tMaxX += tDeltaX;
            }
            else if (i == endI || tMaxY < tMaxX - TraversalEpsilon)
            {
                j += stepY;
                tMaxY += tDeltaY;
            }
            else
            {
                if (!IsOutsideTraversalCell(i + stepX, j, verticalBoundary, horizontalBoundary)
                    || !IsOutsideTraversalCell(i, j + stepY, verticalBoundary, horizontalBoundary))
                {
                    return false;
                }

                i += stepX;
                j += stepY;
                tMaxX += tDeltaX;
                tMaxY += tDeltaY;
            }

            if (!IsOutsideTraversalCell(i, j, verticalBoundary, horizontalBoundary))
            {
                return false;
            }
        }

        return true;
    }


    private bool IsOutsideCell(int i, int j) =>
        i < 0 || j < 0 || i >= Cols || j >= Rows || _cells[i + (j * Cols)] == Outside;


    private bool IsOutsideTraversalCell(int i, int j, bool verticalBoundary, bool horizontalBoundary)
    {
        return IsOutsideCell(i, j)
            && (!verticalBoundary || IsOutsideCell(i - 1, j))
            && (!horizontalBoundary || IsOutsideCell(i, j - 1)) && (!verticalBoundary
            || !horizontalBoundary
            || IsOutsideCell(i - 1, j - 1));
    }
}

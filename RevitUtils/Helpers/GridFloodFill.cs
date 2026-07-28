using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

/// <summary>
/// Дискретизированная занятость плана + flood-fill «снаружи».
/// Заменяет точечный hull как фильтр периметра: периметрная стена отличается тем, что
/// пространство за её наружной гранью соединяется с бесконечным «снаружи»; внутренняя
/// перегородка открывается в замкнутую комнату. Flood-fill с границы сетки помечает
/// «снаружи» все достижимые ячейки; замкнутые карманы (комнаты, колодцы) недостижимы.
///.</summary>
public sealed class GridFloodFill
{
    private readonly double _invCell;
    private readonly double _originX;
    private readonly double _originY;
    private readonly bool[,] _occupied;
    private readonly bool[,] _outside;

    private GridFloodFill(double originX, double originY, double cellSizeFt, int cols, int rows)
    {
        _originX = originX;
        _originY = originY;
        _invCell = 1.0 / cellSizeFt;
        Cols = cols;
        Rows = rows;
        _occupied = new bool[cols, rows];
        _outside = new bool[cols, rows];
    }

    /// <summary>Создаёт сетку по bounding box (с отступом margin), занятость пустая.
    /// Flood-fill НЕ запускается — вызови <see cref="RunFloodFill"/> после разметки занятости.</summary>
    /// <param name="min">Нижний угол bbox точек/футпринтов (футы).</param>
    /// <param name="max">Верхний угол bbox.</param>
    /// <param name="cellSizeFt">Шаг сетки (футы).</param>
    /// <param name="marginFt">Отступ вокруг bbox, чтобы граница сетки была гарантированно «снаружи».</param>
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

    /// <summary>Шаг сетки (футы).</summary>
    public double CellSize => 1.0 / _invCell;

    /// <summary>Полуширина, которой стена РЕАЛЬНО штампуется в растр (см. <see cref="MarkRectOccupied"/>):
    /// не тоньше половины ячейки. Единственный владелец правила — вызывающий, ставящий пробы рядом
    /// со стеной, обязан спрашивать здесь, иначе проба попадёт в собственный футпринт стены.</summary>
    public double StampHalfWidth(double halfWidthFt) => Math.Max(halfWidthFt, CellSize * 0.5);

    private (int I, int J) Snap(double x, double y) => (
        (int)Math.Floor((x - _originX) * _invCell),
        (int)Math.Floor((y - _originY) * _invCell));

    private bool InBounds(int i, int j) => i >= 0 && j >= 0 && i < Cols && j < Rows;

    /// <summary>Отметить занятой истинную форму футпринта стены: отрезок оси, раздутый на halfWidth
    /// (капсула — прямоугольник + скруглённые торцы). Клетка занята iff её центр в пределах halfWidth
    /// от отрезка. Заменяет axis-aligned bbox, который на диагональных стенах раздувался до ×√2 и
    /// хоронил соседние ячейки/пробы (см. Docs/AutoDimension.md, известные дефекты).
    /// halfWidthFt поднимается минимум до половины ячейки — тонкая/безтолщинная стена (curtain wall,
    /// framing) всё равно запечатывает ≥1 ячейку и не создаёт дыру в оболочке.</summary>
    public void MarkRectOccupied(XYZ segStart, XYZ segEnd, double halfWidthFt)
    {
        double cellSize = CellSize;
        double halfWidth = StampHalfWidth(halfWidthFt);

        double dx = segEnd.X - segStart.X;
        double dy = segEnd.Y - segStart.Y;
        double lenSq = (dx * dx) + (dy * dy);

        double minX = Math.Min(segStart.X, segEnd.X) - halfWidth;
        double maxX = Math.Max(segStart.X, segEnd.X) + halfWidth;
        double minY = Math.Min(segStart.Y, segEnd.Y) - halfWidth;
        double maxY = Math.Max(segStart.Y, segEnd.Y) + halfWidth;

        (int i0, int j0) = Snap(minX, minY);
        (int i1, int j1) = Snap(maxX, maxY);

        double halfWidthSq = halfWidth * halfWidth;

        for (int i = Math.Max(0, i0); i <= Math.Min(Cols - 1, i1); i++)
        {
            double cx = _originX + ((i + 0.5) * cellSize);
            for (int j = Math.Max(0, j0); j <= Math.Min(Rows - 1, j1); j++)
            {
                double cy = _originY + ((j + 0.5) * cellSize);
                if (DistancePointToSegmentSq(cx, cy, segStart.X, segStart.Y, dx, dy, lenSq) <= halfWidthSq)
                {
                    _occupied[i, j] = true;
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

    /// <summary>
    /// Отметить axis-aligned bbox занятым (колонны/фрейминг).
    /// </summary>
    public void MarkBoxOccupied(XYZ min, XYZ max)
    {
        (int i0, int j0) = Snap(min.X, min.Y);
        (int i1, int j1) = Snap(max.X, max.Y);

        for (int i = Math.Max(0, i0); i <= Math.Min(Cols - 1, i1); i++)
        {
            for (int j = Math.Max(0, j0); j <= Math.Min(Rows - 1, j1); j++)
            {
                _occupied[i, j] = true;
            }
        }
    }

    /// <summary>BFS flood-fill с границы сетки по свободным ячейкам → пометить «снаружи».
    /// Вызвать ПОСЛЕ всей разметки занятости.</summary>
    public void RunFloodFill()
    {
        var queue = new Queue<(int I, int J)>();

        for (int i = 0; i < Cols; i++)
        {
            EnqueueIfFree(queue, i, 0);
            EnqueueIfFree(queue, i, Rows - 1);
        }

        for (int j = 0; j < Rows; j++)
        {
            EnqueueIfFree(queue, 0, j);
            EnqueueIfFree(queue, Cols - 1, j);
        }

        while (queue.Count > 0)
        {
            (int i, int j) = queue.Dequeue();
            EnqueueIfFree(queue, i + 1, j);
            EnqueueIfFree(queue, i - 1, j);
            EnqueueIfFree(queue, i, j + 1);
            EnqueueIfFree(queue, i, j - 1);
        }
    }

    private void EnqueueIfFree(Queue<(int I, int J)> queue, int i, int j)
    {
        if (!InBounds(i, j) || _occupied[i, j] || _outside[i, j])
        {
            return;
        }

        _outside[i, j] = true;
        queue.Enqueue((i, j));
    }

    /// <summary>
    /// Ячейка в точке помечена «снаружи» (свободна и достижима flood-fill с границы сетки).
    /// </summary>
    public bool IsOutside(double x, double y)
    {
        (int i, int j) = Snap(x, y);
        return InBounds(i, j) && _outside[i, j];
    }

    /// <summary>
    /// Статус ячейки для диагностики: outside / occupied / inside / out-of-bounds.
    /// </summary>
    public string CellStatus(double x, double y)
    {
        (int i, int j) = Snap(x, y);
        return !InBounds(i, j) ? "oob" : _outside[i, j] ? "outside" : _occupied[i, j] ? "occupied" : "inside";
    }

}

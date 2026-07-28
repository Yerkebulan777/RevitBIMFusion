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

    private (int I, int J) Snap(XYZ p) => (
        (int)Math.Floor((p.X - _originX) * _invCell),
        (int)Math.Floor((p.Y - _originY) * _invCell));

    private bool InBounds(int i, int j) => i >= 0 && j >= 0 && i < Cols && j < Rows;

    /// <summary>Отметить занятой истинную форму футпринта стены: отрезок оси, раздутый на halfWidth
    /// (капсула — прямоугольник + скруглённые торцы). Клетка занята iff её центр в пределах halfWidth
    /// от отрезка. Заменяет axis-aligned bbox, который на диагональных стенах раздувался до ×√2 и
    /// хоронил соседние ячейки/пробы (см. Docs/ExteriorWallDetection.md, дефект D1).
    /// halfWidthFt поднимается минимум до половины ячейки — тонкая/безтолщинная стена (curtain wall,
    /// framing) всё равно запечатывает ≥1 ячейку и не создаёт дыру в оболочке (дефект D2).</summary>
    public void MarkRectOccupied(XYZ segStart, XYZ segEnd, double halfWidthFt)
    {
        double cellSize = 1.0 / _invCell;
        double halfWidth = Math.Max(halfWidthFt, cellSize * 0.5);

        double dx = segEnd.X - segStart.X;
        double dy = segEnd.Y - segStart.Y;
        double lenSq = (dx * dx) + (dy * dy);

        double minX = Math.Min(segStart.X, segEnd.X) - halfWidth;
        double maxX = Math.Max(segStart.X, segEnd.X) + halfWidth;
        double minY = Math.Min(segStart.Y, segEnd.Y) - halfWidth;
        double maxY = Math.Max(segStart.Y, segEnd.Y) + halfWidth;

        (int i0, int j0) = Snap(new XYZ(minX, minY, 0));
        (int i1, int j1) = Snap(new XYZ(maxX, maxY, 0));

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
        (int i0, int j0) = Snap(min);
        (int i1, int j1) = Snap(max);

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
    /// Ячейка в точке помечена «снаружи» (достижима flood-fill с границы или малый карман).
    /// </summary>
    public bool IsOutside(XYZ p)
    {
        (int i, int j) = Snap(p);
        return InBounds(i, j) && _outside[i, j];
    }

    /// <summary>
    /// Статус ячейки для диагностики: outside / occupied / inside / out-of-bounds.
    /// </summary>
    public string CellStatus(XYZ p)
    {
        (int i, int j) = Snap(p);
        return !InBounds(i, j) ? "oob" : _outside[i, j] ? "outside" : _occupied[i, j] ? "occupied" : "inside";
    }

    /// <summary>
    /// Помечает «снаружи» свободные замкнутые карманы площадью &lt; maxPocketAreaFt².
    /// Запускать ПОСЛЕ <see cref="RunFloodFill"/>. Большие комнаты/дворы остаются «внутри»;
    /// малые балконы/щели двойных стен становятся «снаружи» → ограждающие их стены = периметр.
    /// </summary>
    public int PromoteSmallPockets(double maxPocketAreaFt2)
    {
        double cellArea = 1.0 / _invCell * (1.0 / _invCell);
        int maxPocketCells = Math.Max(1, (int)(maxPocketAreaFt2 / cellArea));

        bool[,] visited = new bool[Cols, Rows];

        int promoted = 0;

        for (int si = 0; si < Cols; si++)
        {
            for (int sj = 0; sj < Rows; sj++)
            {
                // Стартовая ячейка: свободная, не «снаружи», не посещённая.
                if (_occupied[si, sj] || _outside[si, sj] || visited[si, sj])
                {
                    continue;
                }

                // Связная компонента кармана (4-соседи).
                var pocket = new List<(int I, int J)>();
                var queue = new Queue<(int I, int J)>();
                queue.Enqueue((si, sj));
                visited[si, sj] = true;

                while (queue.Count > 0)
                {
                    (int i, int j) = queue.Dequeue();

                    pocket.Add((i, j));

                    EnqueuePocket(queue, visited, i + 1, j);
                    EnqueuePocket(queue, visited, i - 1, j);
                    EnqueuePocket(queue, visited, i, j + 1);
                    EnqueuePocket(queue, visited, i, j - 1);
                }

                if (pocket.Count <= maxPocketCells)
                {
                    foreach ((int i, int j) in pocket)
                    {
                        _outside[i, j] = true;
                    }

                    promoted += pocket.Count;
                }
            }
        }

        return promoted;
    }

    private void EnqueuePocket(Queue<(int I, int J)> queue, bool[,] visited, int i, int j)
    {
        if (!InBounds(i, j) || _occupied[i, j] || _outside[i, j] || visited[i, j])
        {
            return;
        }

        visited[i, j] = true;
        queue.Enqueue((i, j));
    }



}

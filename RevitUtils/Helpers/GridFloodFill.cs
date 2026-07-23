using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

/// <summary>Дискретизированная занятость плана + flood-fill «снаружи».
/// Заменяет точечный hull как фильтр периметра: периметрная стена отличается тем, что
/// пространство за её наружной гранью соединяется с бесконечным «снаружи»; внутренняя
/// перегородка открывается в замкнутую комнату. Flood-fill с границы сетки помечает
/// «снаружи» все достижимые ячейки; замкнутые карманы (комнаты, колодцы) недостижимы.
///
/// Порядок использования: <see cref="Build"/> → <see cref="MarkRectOccupied"/>/<see cref="MarkBoxOccupied"/>
/// → <see cref="RunFloodFill"/> → <see cref="IsOutside"/>.</summary>
public sealed class GridFloodFill
{
    private readonly double _invCell;
    private readonly double _originX;
    private readonly double _originY;
    private readonly bool[,] _occupied;
    private readonly bool[,] _outside;
    private readonly int _cols;
    private readonly int _rows;

    private GridFloodFill(double originX, double originY, double cellSizeFt, int cols, int rows)
    {
        _originX = originX;
        _originY = originY;
        _invCell = 1.0 / cellSizeFt;
        _cols = cols;
        _rows = rows;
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

    public int Cols => _cols;
    public int Rows => _rows;

    private (int I, int J) Snap(XYZ p) => (
        (int)Math.Floor((p.X - _originX) * _invCell),
        (int)Math.Floor((p.Y - _originY) * _invCell));

    private bool InBounds(int i, int j) => i >= 0 && j >= 0 && i < _cols && j < _rows;

    /// <summary>Отметить прямоугольный футпринт стены (axis ± halfWidth) занятым.
    /// Аппроксимация bbox вместо точного повёрнутого прямоугольника.</summary>
    public void MarkRectOccupied(XYZ segStart, XYZ segEnd, double halfWidthFt)
    {
        // ponytail: bbox футпринта вместо точного повёрнутого прямоугольника. Для тонких стен
        // (halfWidth ≪ длины) bbox ≈ прямоугольник. Потолок: очень длинные диагональные стены
        // раздуются по bbox, но на flood-fill это влияет слабо.
        double minX = Math.Min(segStart.X, segEnd.X) - halfWidthFt;
        double maxX = Math.Max(segStart.X, segEnd.X) + halfWidthFt;
        double minY = Math.Min(segStart.Y, segEnd.Y) - halfWidthFt;
        double maxY = Math.Max(segStart.Y, segEnd.Y) + halfWidthFt;
        MarkBoxOccupied(new XYZ(minX, minY, 0), new XYZ(maxX, maxY, 0));
    }

    /// <summary>Отметить axis-aligned bbox занятым (колонны/фрейминг).</summary>
    public void MarkBoxOccupied(XYZ min, XYZ max)
    {
        (int i0, int j0) = Snap(min);
        (int i1, int j1) = Snap(max);
        for (int i = Math.Max(0, i0); i <= Math.Min(_cols - 1, i1); i++)
        {
            for (int j = Math.Max(0, j0); j <= Math.Min(_rows - 1, j1); j++)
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

        for (int i = 0; i < _cols; i++)
        {
            EnqueueIfFree(queue, i, 0);
            EnqueueIfFree(queue, i, _rows - 1);
        }

        for (int j = 0; j < _rows; j++)
        {
            EnqueueIfFree(queue, 0, j);
            EnqueueIfFree(queue, _cols - 1, j);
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

    /// <summary>Ячейка в точке помечена «снаружи» (достижима flood-fill с границы).</summary>
    public bool IsOutside(XYZ p)
    {
        (int i, int j) = Snap(p);
        return InBounds(i, j) && _outside[i, j];
    }
}

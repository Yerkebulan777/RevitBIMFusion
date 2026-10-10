namespace AutoDimensionModule.Services;

internal readonly record struct XyBox(double MinX, double MinY, double MaxX, double MaxY)
{
    internal static XyBox FromUnordered(double minX, double minY, double maxX, double maxY)
    {
        if (minX > maxX)
        {
            (minX, maxX) = (maxX, minX);
        }

        if (minY > maxY)
        {
            (minY, maxY) = (maxY, minY);
        }

        return new XyBox(minX, minY, maxX, maxY);
    }

    internal static XyBox FromCorners(double x0, double y0, double x1, double y1, double pad = 0)
    {
        XyBox box = FromUnordered(x0, y0, x1, y1);
        return new XyBox(box.MinX - pad, box.MinY - pad, box.MaxX + pad, box.MaxY + pad);
    }

    internal static XyBox Around(double x, double y, double pad) =>
        new(x - pad, y - pad, x + pad, y + pad);

    internal bool Overlaps(XyBox other) =>
        MinX <= other.MaxX && MaxX >= other.MinX && MinY <= other.MaxY && MaxY >= other.MinY;

    internal XyBox Expand(double margin) => new(MinX - margin, MinY - margin, MaxX + margin, MaxY + margin);

    internal XyBox Union(XyBox other) => new(
        Math.Min(MinX, other.MinX),
        Math.Min(MinY, other.MinY),
        Math.Max(MaxX, other.MaxX),
        Math.Max(MaxY, other.MaxY));

    // gap > 0: касание ближе зазора — не пересечение. 1e-9 — допуск раскладки текста.
    internal bool Intersects(XyBox other, double gap = 1e-9) =>
        MinX + gap < other.MaxX && MaxX - gap > other.MinX
        && MinY + gap < other.MaxY && MaxY - gap > other.MinY;

    // Отрезок (ax, ay)–(bx, by) внутри рамки дольше minLength (та же единица). Касание краем — нет.
    internal bool Crossed(double ax, double ay, double bx, double by, double minLength)
    {
        double dx = bx - ax;
        double dy = by - ay;
        double enter = 0;
        double leave = 1;
        if (!Clip(-dx, ax - MinX, ref enter, ref leave) || !Clip(dx, MaxX - ax, ref enter, ref leave)
            || !Clip(-dy, ay - MinY, ref enter, ref leave) || !Clip(dy, MaxY - ay, ref enter, ref leave))
        {
            return false;
        }

        return (leave - enter) * Math.Sqrt((dx * dx) + (dy * dy)) > minLength;
    }

    // Допуск — футы (внутренние единицы Revit). Отрезок на грани (p ≈ 0, q ≈ 0) — не внутри.
    private const double ClipTolerance = 1e-9;

    // Liang–Barsky: сужает доли [enter; leave] по одной границе. Условие p·t ≤ q.
    private static bool Clip(double p, double q, ref double enter, ref double leave)
    {
        if (Math.Abs(p) <= ClipTolerance)
        {
            return q > ClipTolerance;
        }

        double t = q / p;
        if (p < 0)
        {
            if (t > leave)
            {
                return false;
            }

            enter = Math.Max(enter, t);
        }
        else
        {
            if (t < enter)
            {
                return false;
            }

            leave = Math.Min(leave, t);
        }

        return true;
    }
}

// Равномерная сетка AABB: Visit возвращает только ячейки, которые могут пересечься с запросом.
// Ложные срабатывания допустимы; окончательное решение — предикат вызывающего.
internal sealed class PlanXyIndex(double cellSize)
{
    private const int MaxCells = 256;

    private readonly double _cellSize = Math.Max(cellSize, 1e-6);
    private readonly Dictionary<(long X, long Y), List<int>> _cells = [];
    private readonly Dictionary<int, XyBox> _boxes = [];
    private readonly List<int> _oversized = [];
    private readonly HashSet<int> _seen = [];

    internal int OversizedCount => _oversized.Count;

    internal void Add(int id, XyBox box)
    {
        box = XyBox.FromUnordered(box.MinX, box.MinY, box.MaxX, box.MaxY);
        _boxes.Add(id, box);
        (long cellMinX, long cellMinY, long cellMaxX, long cellMaxY) = Cells(box);
        if (IsOversized(cellMinX, cellMinY, cellMaxX, cellMaxY))
        {
            _oversized.Add(id);
            return;
        }

        for (long x = cellMinX; x <= cellMaxX; x++)
        {
            for (long y = cellMinY; y <= cellMaxY; y++)
            {
                var key = (x, y);
                if (!_cells.TryGetValue(key, out List<int>? items))
                {
                    items = [];
                    _cells.Add(key, items);
                }

                items.Add(id);
            }
        }
    }

    internal void Remove(int id)
    {
        if (!_boxes.TryGetValue(id, out XyBox box))
        {
            return;
        }

        _boxes.Remove(id);
        if (_oversized.Remove(id))
        {
            return;
        }

        (long cellMinX, long cellMinY, long cellMaxX, long cellMaxY) = Cells(box);
        for (long x = cellMinX; x <= cellMaxX; x++)
        {
            for (long y = cellMinY; y <= cellMaxY; y++)
            {
                if (_cells.TryGetValue((x, y), out List<int>? items) && items.Remove(id) && items.Count == 0)
                {
                    _cells.Remove((x, y));
                }
            }
        }
    }

    internal void Visit(XyBox query, Action<int> visitor) =>
        _ = Visit(query, id =>
        {
            visitor(id);
            return true;
        });

    // false — visitor вернул false (ранний выход); true — обошли всех кандидатов.
    internal bool Visit(XyBox query, Func<int, bool> visitor)
    {
        query = XyBox.FromUnordered(query.MinX, query.MinY, query.MaxX, query.MaxY);
        (long cellMinX, long cellMinY, long cellMaxX, long cellMaxY) = Cells(query);
        if (IsOversized(cellMinX, cellMinY, cellMaxX, cellMaxY))
        {
            foreach (KeyValuePair<int, XyBox> item in _boxes)
            {
                if (item.Value.Overlaps(query) && !visitor(item.Key))
                {
                    return false;
                }
            }

            return true;
        }

        _seen.Clear();
        for (long x = cellMinX; x <= cellMaxX; x++)
        {
            for (long y = cellMinY; y <= cellMaxY; y++)
            {
                if (!_cells.TryGetValue((x, y), out List<int>? items))
                {
                    continue;
                }

                foreach (int id in items)
                {
                    if (_seen.Add(id) && _boxes[id].Overlaps(query) && !visitor(id))
                    {
                        return false;
                    }
                }
            }
        }

        foreach (int id in _oversized)
        {
            if (_boxes[id].Overlaps(query) && !visitor(id))
            {
                return false;
            }
        }

        return true;
    }

    private (long MinX, long MinY, long MaxX, long MaxY) Cells(XyBox box)
    {
        long cellMinX = (long)Math.Floor(box.MinX / _cellSize);
        long cellMinY = (long)Math.Floor(box.MinY / _cellSize);
        long cellMaxX = (long)Math.Floor(box.MaxX / _cellSize);
        long cellMaxY = (long)Math.Floor(box.MaxY / _cellSize);
        return (cellMinX, cellMinY, cellMaxX, cellMaxY);
    }

    private static bool IsOversized(long minX, long minY, long maxX, long maxY)
    {
        double width = (double)maxX - minX + 1;
        double height = (double)maxY - minY + 1;
        return width > MaxCells || height > MaxCells || (width * height) > MaxCells;
    }
}

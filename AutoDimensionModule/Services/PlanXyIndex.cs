namespace AutoDimensionModule.Services;

internal readonly record struct XyBox(double MinX, double MinY, double MaxX, double MaxY)
{
    internal static XyBox FromUnordered(double minX, double minY, double maxX, double maxY) =>
        new(Math.Min(minX, maxX), Math.Min(minY, maxY), Math.Max(minX, maxX), Math.Max(minY, maxY));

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

    internal bool Intersects(XyBox other, double gap = 1e-9) =>
        MinX + gap < other.MaxX && MaxX - gap > other.MinX
        && MinY + gap < other.MaxY && MaxY - gap > other.MinY;
}

internal sealed class PlanXyIndex(double cellSize)
{
    private const int MaxCells = 256;

    // Посетитель без бокса и замыкания: обход — самый горячий путь раскладки.
    internal interface IVisitor
    {
        public bool Visit(int id, XyBox box);
    }

    private readonly double _cellSize = Math.Max(cellSize, 1e-6);
    private readonly Dictionary<(long X, long Y), List<int>> _cells = [];
    private readonly Dictionary<int, XyBox> _boxes = [];
    private readonly List<int> _oversized = [];
    // Отметки посещений вместо HashSet: id — плотные индексы, проверка по массиву дешевле хеширования.
    private int[] _seen = [];
    private int _stamp;

    internal int OversizedCount => _oversized.Count;

    internal static PlanXyIndex FromQuads(IReadOnlyList<TextLayout.LabelQuad> quads, double cellSize)
    {
        var index = new PlanXyIndex(cellSize);
        for (int k = 0; k < quads.Count; k++)
        {
            index.Add(k, quads[k].Bounds);
        }

        return index;
    }

    internal void Add(int id, XyBox box)
    {
        EnsureSeen(id);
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

    internal void Visit(XyBox query, Action<int> visitor)
    {
        var adapter = new ActionVisitor(visitor);
        _ = Visit(query, ref adapter);
    }

    internal bool Visit(XyBox query, Func<int, bool> visitor)
    {
        var adapter = new FuncVisitor(visitor);
        return Visit(query, ref adapter);
    }

    internal bool Visit<TVisitor>(XyBox query, ref TVisitor visitor) where TVisitor : struct, IVisitor
    {
        query = XyBox.FromUnordered(query.MinX, query.MinY, query.MaxX, query.MaxY);
        (long cellMinX, long cellMinY, long cellMaxX, long cellMaxY) = Cells(query);
        if (IsOversized(cellMinX, cellMinY, cellMaxX, cellMaxY))
        {
            foreach (KeyValuePair<int, XyBox> item in _boxes)
            {
                if (item.Value.Overlaps(query) && !visitor.Visit(item.Key, item.Value))
                {
                    return false;
                }
            }

            return true;
        }

        int stamp = NextStamp();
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
                    if (MarkSeen(id, stamp) && _boxes[id].Overlaps(query) && !visitor.Visit(id, _boxes[id]))
                    {
                        return false;
                    }
                }
            }
        }

        foreach (int id in _oversized)
        {
            if (_boxes[id].Overlaps(query) && !visitor.Visit(id, _boxes[id]))
            {
                return false;
            }
        }

        return true;
    }

    private void EnsureSeen(int id)
    {
        if (id >= _seen.Length)
        {
            Array.Resize(ref _seen, Math.Max(id + 1, Math.Max(16, _seen.Length * 2)));
        }
    }

    private int NextStamp()
    {
        if (_stamp == int.MaxValue)
        {
            Array.Clear(_seen, 0, _seen.Length);
            _stamp = 0;
        }

        return ++_stamp;
    }

    private bool MarkSeen(int id, int stamp)
    {
        if (_seen[id] == stamp)
        {
            return false;
        }

        _seen[id] = stamp;
        return true;
    }

    private readonly struct FuncVisitor(Func<int, bool> visitor) : IVisitor
    {
        public bool Visit(int id, XyBox box) => visitor(id);
    }

    private readonly struct ActionVisitor(Action<int> visitor) : IVisitor
    {
        public bool Visit(int id, XyBox box)
        {
            visitor(id);
            return true;
        }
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

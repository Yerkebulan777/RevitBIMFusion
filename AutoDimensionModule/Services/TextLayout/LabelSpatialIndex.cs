namespace AutoDimensionModule.Services.TextLayout;
internal sealed class LabelSpatialIndex(double cellSize)
{
    private const int MaxCells = 256;
    private readonly double _cellSize = Math.Max(cellSize, 1e-6);

    internal static LabelSpatialIndex ForLabels(double height) => new(height * 8);
    private readonly Dictionary<(long X, long Y), List<int>> _cells = [];
    private readonly Dictionary<int, LabelBox> _boxes = [];
    private readonly List<int> _oversized = [];
    private readonly HashSet<int> _seen = [];
    internal int OversizedCount => _oversized.Count;
    internal void Add(int id, LabelBox box)
    {
        _boxes.Add(id, box);
        var bounds = Cells(box);
        if (IsOversized(bounds))
        {
            _oversized.Add(id);
            return;
        }

        for (var x = bounds.MinX; x <= bounds.MaxX; x++)
        {
            for (var y = bounds.MinY; y <= bounds.MaxY; y++)
            {
                var key = (x, y);
                if (!_cells.TryGetValue(key, out var items))
                {
                    _cells.Add(key, items = []);
                }

                items.Add(id);
            }
        }
    }

    internal bool Visit(LabelBox box, Func<int, bool> visitor)
    {
        var bounds = Cells(box);
        if (IsOversized(bounds))
        {
            foreach (var item in _boxes)
            {
                if (item.Value.Intersects(box) && !visitor(item.Key))
                {
                    return false;
                }
            }

            return true;
        }

        _seen.Clear();
        for (var x = bounds.MinX; x <= bounds.MaxX; x++)
        {
            for (var y = bounds.MinY; y <= bounds.MaxY; y++)
            {
                if (!_cells.TryGetValue((x, y), out var items))
                {
                    continue;
                }

                foreach (var id in items)
                {
                    if (_seen.Add(id) && _boxes[id].Intersects(box) && !visitor(id))
                    {
                        return false;
                    }
                }
            }
        }

        foreach (var id in _oversized)
        {
            if (_boxes[id].Intersects(box) && !visitor(id))
            {
                return false;
            }
        }

        return true;
    }

    private (long MinX, long MinY, long MaxX, long MaxY) Cells(LabelBox box)
    {
        var minX = (long)Math.Floor(box.MinX / _cellSize);
        var minY = (long)Math.Floor(box.MinY / _cellSize);
        var maxX = (long)Math.Floor(box.MaxX / _cellSize);
        var maxY = (long)Math.Floor(box.MaxY / _cellSize);
        return (minX, minY, maxX, maxY);
    }

    private static bool IsOversized((long MinX, long MinY, long MaxX, long MaxY) bounds)
    {
        var width = (double)bounds.MaxX - bounds.MinX + 1;
        var height = (double)bounds.MaxY - bounds.MinY + 1;
        return width > MaxCells || height > MaxCells || width * height > MaxCells;
    }
}

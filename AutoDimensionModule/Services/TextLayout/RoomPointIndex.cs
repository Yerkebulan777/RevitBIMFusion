namespace AutoDimensionModule.Services.TextLayout;

internal sealed class RoomPointIndex<TRoom>
    where TRoom : class
{
    internal const double CellSizeFt = 10;

    private readonly PlanXyIndex _index = new(CellSizeFt);
    private readonly List<(TRoom Room, LabelPoint[][] Loops)> _rooms = [];

    internal int Count => _rooms.Count;

    internal void Add(TRoom room, IEnumerable<IEnumerable<LabelPoint>> loops)
    {
        LabelPoint[][] kept = [.. loops.Select(static loop => loop.ToArray()).Where(static loop => loop.Length >= 3)];
        if (kept.Length == 0)
        {
            return;
        }

        LabelPoint[] all = [.. kept.SelectMany(static loop => loop)];
        _index.Add(_rooms.Count, new XyBox(all.Min(static p => p.X), all.Min(static p => p.Y), all.Max(static p => p.X), all.Max(static p => p.Y)));
        _rooms.Add((room, kept));
    }

    internal TRoom? FindRoomAt(LabelPoint point)
    {
        int found = int.MaxValue;
        _index.Visit(new XyBox(point.X, point.Y, point.X, point.Y), id =>
        {
            if (id < found && IsInsideBoundary(_rooms[id].Loops, point))
            {
                found = id;
            }

            return true;
        });
        return found == int.MaxValue ? null : _rooms[found].Room;
    }

    private static bool IsInsideBoundary(LabelPoint[][] loops, LabelPoint point)
    {
        bool inside = false;
        foreach (LabelPoint[] loop in loops)
        {
            for (int i = 0, j = loop.Length - 1; i < loop.Length; j = i++)
            {
                LabelPoint a = loop[i];
                LabelPoint b = loop[j];
                if ((a.Y > point.Y) != (b.Y > point.Y) && point.X < ((b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y)) + a.X)
                {
                    inside = !inside;
                }
            }
        }

        return inside;
    }
}

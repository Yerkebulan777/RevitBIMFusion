using AutoDimensionModule.Lines;

namespace AutoDimensionModule.TextLayout;

internal sealed class RoomPointIndex<TRoom>
    where TRoom : class
{
    internal const double CellSizeFt = 10;

    private readonly PlanXyIndex _index = new(CellSizeFt);
    private readonly List<(TRoom Room, LabelPoint[][] Loops)> _rooms = [];

    internal void Add(TRoom room, IEnumerable<IEnumerable<LabelPoint>> loops)
    {
        LabelPoint[][] kept = [.. loops
            .Select(static loop => loop.ToArray())
            .Where(static loop => loop.Length >= 3)];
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
            if (id < found && IsInsideAnyLoop(point, _rooms[id].Loops))
            {
                found = id;
            }

            return true;
        });
        return found == int.MaxValue ? null : _rooms[found].Room;
    }

    private static bool IsInsideAnyLoop(LabelPoint point, LabelPoint[][] loops)
    {
        bool inside = false;
        foreach (LabelPoint[] loop in loops)
        {
            inside ^= IsInsideLoop(point, loop);
        }

        return inside;
    }

    // Even-odd ray casting, как PlanarMath.IsPointInsidePolygon.
    private static bool IsInsideLoop(LabelPoint point, LabelPoint[] polygon)
    {
        if (polygon.Length < 3)
        {
            return false;
        }

        bool inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            if ((polygon[i].Y > point.Y) != (polygon[j].Y > point.Y)
                && point.X < ((polygon[j].X - polygon[i].X) * (point.Y - polygon[i].Y) / (polygon[j].Y - polygon[i].Y)) + polygon[i].X)
            {
                inside = !inside;
            }
        }

        return inside;
    }
}

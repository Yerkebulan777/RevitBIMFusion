using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services.TextLayout;

internal sealed class RoomPointIndex<TRoom>
    where TRoom : class
{
    internal const double CellSizeFt = 10;

    private readonly PlanXyIndex _index = new(CellSizeFt);
    private readonly List<(TRoom Room, XYZ[][] Loops)> _rooms = [];

    internal int Count => _rooms.Count;

    internal void Add(TRoom room, IEnumerable<IEnumerable<LabelPoint>> loops)
    {
        XYZ[][] kept = [.. loops
            .Select(static loop => loop.Select(static point => new XYZ(point.X, point.Y, 0)).ToArray())
            .Where(static loop => loop.Length >= 3)];
        if (kept.Length == 0)
        {
            return;
        }

        XYZ[] all = [.. kept.SelectMany(static loop => loop)];
        _index.Add(_rooms.Count, new XyBox(all.Min(static p => p.X), all.Min(static p => p.Y), all.Max(static p => p.X), all.Max(static p => p.Y)));
        _rooms.Add((room, kept));
    }

    internal TRoom? FindRoomAt(LabelPoint point)
    {
        int found = int.MaxValue;
        var query = new XYZ(point.X, point.Y, 0);
        _index.Visit(new XyBox(point.X, point.Y, point.X, point.Y), id =>
        {
            if (id < found && PlanarMath.IsPointInsidePolygon(query, _rooms[id].Loops))
            {
                found = id;
            }

            return true;
        });
        return found == int.MaxValue ? null : _rooms[found].Room;
    }
}

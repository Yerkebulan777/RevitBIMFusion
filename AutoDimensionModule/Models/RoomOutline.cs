using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Models;

// Внешний контур помещения (без дыр) и его габарит: дотягивание (08) проверяет, вошёл ли хвост линии в помещение.
internal sealed class RoomOutline
{
    private readonly IReadOnlyList<XYZ> _outer;
    private readonly double _minX;
    private readonly double _maxX;
    private readonly double _minY;
    private readonly double _maxY;

    internal RoomOutline(RoomRef room, IReadOnlyList<XYZ> outer)
    {
        Room = room;
        _outer = outer;
        _minX = outer.Min(static point => point.X);
        _maxX = outer.Max(static point => point.X);
        _minY = outer.Min(static point => point.Y);
        _maxY = outer.Max(static point => point.Y);
    }

    internal RoomRef Room { get; }

    // Габарит отсекает дальние помещения до лучевого теста. На самой границе контура ответ не определён.
    internal bool Contains(XYZ point)
        => point.X >= _minX && point.X <= _maxX && point.Y >= _minY && point.Y <= _maxY
            && PlanarMath.IsPointInsidePolygon(point, _outer);
}

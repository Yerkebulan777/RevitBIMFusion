using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using GeometryUtils;

namespace AutoDimensionModule.Rooms;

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
        _minX = outer.Min(static p => p.X);
        _maxX = outer.Max(static p => p.X);
        _minY = outer.Min(static p => p.Y);
        _maxY = outer.Max(static p => p.Y);
    }

    internal RoomRef Room { get; }

    internal bool Contains(XYZ point)
        => point.X >= _minX && point.X <= _maxX && point.Y >= _minY && point.Y <= _maxY
            && PlanarMath.IsPointInsidePolygon(point, _outer);

    internal static XYZ CentroidWithHoles(XYZ outerCenter, double outerArea, IEnumerable<(IReadOnlyList<XYZ> Polygon, double Area)> holes)
    {
        double area = outerArea;
        double momentX = 0;
        double momentY = 0;
        foreach ((IReadOnlyList<XYZ> polygon, double holeArea) in holes)
        {
            if (holeArea <= 0)
            {
                continue;
            }

            XYZ center = PlanarMath.Centroid(polygon);
            momentX += (outerCenter.X - center.X) * holeArea;
            momentY += (outerCenter.Y - center.Y) * holeArea;
            area -= holeArea;
        }

        return area > 1e-9
            ? new XYZ(outerCenter.X + momentX / area, outerCenter.Y + momentY / area, outerCenter.Z)
            : outerCenter;
    }
}

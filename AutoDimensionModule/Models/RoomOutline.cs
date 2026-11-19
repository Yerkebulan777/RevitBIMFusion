using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Models;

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
        double minX = double.MaxValue, maxX = double.MinValue;
        double minY = double.MaxValue, maxY = double.MinValue;
        for (int i = 0; i < outer.Count; i++)
        {
            XYZ p = outer[i];
            if (p.X < minX)
            {
                minX = p.X;
            }

            if (p.X > maxX)
            {
                maxX = p.X;
            }

            if (p.Y < minY)
            {
                minY = p.Y;
            }

            if (p.Y > maxY)
            {
                maxY = p.Y;
            }
        }

        _minX = minX;
        _maxX = maxX;
        _minY = minY;
        _maxY = maxY;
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

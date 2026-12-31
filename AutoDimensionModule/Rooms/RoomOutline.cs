using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using GeometryUtils;

namespace AutoDimensionModule.Rooms;

internal sealed class RoomOutline
{
    private readonly IReadOnlyList<IReadOnlyList<XYZ>> _loops;
    private readonly double _minX;
    private readonly double _maxX;
    private readonly double _minY;
    private readonly double _maxY;

    internal RoomOutline(RoomRef room, IReadOnlyList<XYZ> outer) : this(room, [outer]) { }

    internal RoomOutline(RoomRef room, IReadOnlyList<IReadOnlyList<XYZ>> loops)
    {
        Room = room;
        _loops = loops;
        double minX = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity;
        double maxY = double.NegativeInfinity;
        foreach (IReadOnlyList<XYZ> loop in loops)
        {
            foreach (XYZ point in loop)
            {
                minX = Math.Min(minX, point.X);
                maxX = Math.Max(maxX, point.X);
                minY = Math.Min(minY, point.Y);
                maxY = Math.Max(maxY, point.Y);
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
            && PlanarMath.IsPointInsidePolygon(point, _loops);

    internal bool Intersects(AxisSpan span)
    {
        XYZ start = span.GetPointAt(span.AlongMin);
        XYZ end = span.GetPointAt(span.AlongMax);
        if (Math.Max(start.X, end.X) < _minX || Math.Min(start.X, end.X) > _maxX
            || Math.Max(start.Y, end.Y) < _minY || Math.Min(start.Y, end.Y) > _maxY)
        {
            return false;
        }

        return PlanarMath.SegmentIntersectsPolygonInterior(start, end, _loops);
    }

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

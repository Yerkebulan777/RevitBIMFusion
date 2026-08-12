using GeometryUtils;

namespace AutoDimensionModule.Services;

internal static class RoomLineCornerJoin
{
    private const double GeometryEpsilon = 1e-9;

    internal readonly record struct AxisSpan(
        TopologyPoint Direction,
        TopologyPoint Perpendicular,
        double AlongMin,
        double AlongMax,
        double PerpOffset);

    internal static TopologyPoint PointAt(AxisSpan span, double along) =>
        (span.Direction * along) + (span.Perpendicular * span.PerpOffset);

    internal static bool TryExtendToCorner(
        AxisSpan left,
        AxisSpan right,
        double maxJoin,
        double perpendicularTolerance,
        out AxisSpan extendedLeft,
        out AxisSpan extendedRight,
        out TopologyPoint corner)
    {
        extendedLeft = left;
        extendedRight = right;
        corner = default;

        if (Math.Abs(left.Direction.Dot(right.Direction)) > perpendicularTolerance)
        {
            return false;
        }

        TopologyPoint? hit = PlanarMath.LineIntersection(
            PointAt(left, left.AlongMin),
            left.Direction,
            PointAt(right, right.AlongMin),
            right.Direction,
            GeometryEpsilon);

        if (hit is null)
        {
            return false;
        }

        double leftAlong = hit.Value.Dot(left.Direction);
        double rightAlong = hit.Value.Dot(right.Direction);
        double leftGap = GapToHit(left.AlongMin, left.AlongMax, leftAlong);
        double rightGap = GapToHit(right.AlongMin, right.AlongMax, rightAlong);

        // Оба конца должны не доходить до пересечения: это буква Г, а не Т
        // (попадание внутрь чужого along-интервала, в том числе в пустой зазор merge).
        if (leftGap > maxJoin || rightGap > maxJoin
            || leftGap <= GeometryEpsilon || rightGap <= GeometryEpsilon)
        {
            return false;
        }

        extendedLeft = left with
        {
            AlongMin = Math.Min(left.AlongMin, leftAlong),
            AlongMax = Math.Max(left.AlongMax, leftAlong),
        };
        extendedRight = right with
        {
            AlongMin = Math.Min(right.AlongMin, rightAlong),
            AlongMax = Math.Max(right.AlongMax, rightAlong),
        };
        corner = hit.Value;
        return true;
    }

    internal static bool IsNearCorner(TopologyPoint point, TopologyPoint corner, double maxJoin) =>
        point.DistanceTo(corner) <= maxJoin;

    private static double GapToHit(double alongMin, double alongMax, double alongHit)
    {
        if (alongHit < alongMin)
        {
            return alongMin - alongHit;
        }

        if (alongHit > alongMax)
        {
            return alongHit - alongMax;
        }

        return 0;
    }
}

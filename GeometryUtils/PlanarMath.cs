namespace GeometryUtils;

/// <summary>Общая 2D-математика на <see cref="TopologyPoint"/>: пересечение отрезков, расстояние до прямой, площадь по shoelace-формуле.</summary>
public static class PlanarMath
{
    /// <summary>Расстояние от точки до бесконечной прямой (направление должно быть нормализовано).</summary>
    public static double DistanceToLine(TopologyPoint point, TopologyPoint origin, TopologyPoint direction) =>
        Math.Abs((point - origin).Cross(direction));

    /// <summary>Точка пересечения двух бесконечных прямых или null, если они параллельны.</summary>
    public static TopologyPoint? LineIntersection(
        TopologyPoint leftStart,
        TopologyPoint leftDirection,
        TopologyPoint rightStart,
        TopologyPoint rightDirection,
        double parallelEpsilon)
    {
        double denominator = leftDirection.Cross(rightDirection);

        if (Math.Abs(denominator) <= parallelEpsilon)
        {
            return null;
        }

        TopologyPoint delta = rightStart - leftStart;
        double parameter = delta.Cross(rightDirection) / denominator;
        return leftStart + (leftDirection * parameter);
    }

    /// <summary>
    /// Пересекаются ли два отрезка (включая коллинеарное перекрытие).
    /// <paramref name="parallelEpsilon"/> — порог для определения параллельности (векторное произведение направлений);
    /// <paramref name="tolerance"/> — допуск для проверки принадлежности прямой и перекрытия проекций.
    /// </summary>
    public static bool SegmentsIntersect(
        TopologyPoint leftStart,
        TopologyPoint leftEnd,
        TopologyPoint rightStart,
        TopologyPoint rightEnd,
        double parallelEpsilon,
        double tolerance)
    {
        TopologyPoint leftVector = leftEnd - leftStart;
        TopologyPoint rightVector = rightEnd - rightStart;
        double denominator = leftVector.Cross(rightVector);

        if (Math.Abs(denominator) <= parallelEpsilon)
        {
            TopologyPoint direction = leftVector.Normalize();

            if (DistanceToLine(rightStart, leftStart, direction) > tolerance)
            {
                return false;
            }

            double rightStartProjection = (rightStart - leftStart).Dot(direction);
            double rightEndProjection = (rightEnd - leftStart).Dot(direction);
            double overlapStart = Math.Max(0, Math.Min(rightStartProjection, rightEndProjection));
            double overlapEnd = Math.Min(leftVector.Length, Math.Max(rightStartProjection, rightEndProjection));
            return overlapStart <= overlapEnd + tolerance;
        }

        TopologyPoint delta = rightStart - leftStart;
        double leftParameter = delta.Cross(rightVector) / denominator;
        double rightParameter = delta.Cross(leftVector) / denominator;
        double leftTolerance = tolerance / Math.Max(leftVector.Length, tolerance);
        double rightTolerance = tolerance / Math.Max(rightVector.Length, tolerance);
        return leftParameter >= -leftTolerance
            && leftParameter <= 1 + leftTolerance
            && rightParameter >= -rightTolerance
            && rightParameter <= 1 + rightTolerance;
    }

    /// <summary>Площадь замкнутого контура по формуле Shoelace (знак = ориентация обхода).</summary>
    public static double SignedArea(IReadOnlyList<TopologyPoint> polygon)
    {
        double twiceArea = 0;

        for (int index = 0; index < polygon.Count; index++)
        {
            TopologyPoint current = polygon[index];
            TopologyPoint next = polygon[(index + 1) % polygon.Count];
            twiceArea += (current.X * next.Y) - (next.X * current.Y);
        }

        return twiceArea * 0.5;
    }
}

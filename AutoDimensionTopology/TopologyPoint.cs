namespace AutoDimensionTopology;

/// <summary>Двумерная точка или вектор в единицах входной геометрии.</summary>
public readonly struct TopologyPoint : IEquatable<TopologyPoint>
{
    public TopologyPoint(double x, double y)
    {
        X = x;
        Y = y;
    }

    /// <summary>Координата X.</summary>
    public double X { get; }

    /// <summary>Координата Y.</summary>
    public double Y { get; }

    /// <summary>Длина вектора.</summary>
    public double Length => Math.Sqrt((X * X) + (Y * Y));

    public bool IsZeroLength() => Length <= double.Epsilon;

    public TopologyPoint Normalize()
    {
        double length = Length;
        return length <= double.Epsilon ? new TopologyPoint(0, 0) : this / length;
    }

    public TopologyPoint Negate() => new(-X, -Y);

    public double Dot(TopologyPoint other) => (X * other.X) + (Y * other.Y);

    public double Cross(TopologyPoint other) => (X * other.Y) - (Y * other.X);

    public double DistanceTo(TopologyPoint other) => (this - other).Length;

    public bool Equals(TopologyPoint other) => X.Equals(other.X) && Y.Equals(other.Y);

    public override bool Equals(object? obj) => obj is TopologyPoint other && Equals(other);

    public override int GetHashCode() => unchecked((X.GetHashCode() * 397) ^ Y.GetHashCode());

    public override string ToString() => $"[{X:F3},{Y:F3}]";

    public static TopologyPoint operator +(TopologyPoint left, TopologyPoint right) => new(left.X + right.X, left.Y + right.Y);

    public static TopologyPoint operator -(TopologyPoint left, TopologyPoint right) => new(left.X - right.X, left.Y - right.Y);

    public static TopologyPoint operator *(TopologyPoint point, double scalar) => new(point.X * scalar, point.Y * scalar);

    public static TopologyPoint operator *(double scalar, TopologyPoint point) => point * scalar;

    public static TopologyPoint operator /(TopologyPoint point, double scalar) => new(point.X / scalar, point.Y / scalar);
}

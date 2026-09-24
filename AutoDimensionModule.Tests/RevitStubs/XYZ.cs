// WHY: namespace должен быть Autodesk.Revit.DB — иначе tes-linked Compile Include
// не видит XYZ, а Code Cleanup убирает global using как «неиспользуемый».
namespace Autodesk.Revit.DB;

// Tes-linked stand-in Autodesk.Revit.DB.XYZ: тот же контракт, что у Revit API.
// Add-in собирается с настоящим XYZ; этот тип виден только AutoDimensionModule.Tests.
public sealed class XYZ : IEquatable<XYZ>
{
    public const double ComparisonTolerance = 1e-9;

    public XYZ(double x, double y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static XYZ Zero { get; } = new(0, 0, 0);

    public static XYZ BasisX { get; } = new(1, 0, 0);

    public static XYZ BasisY { get; } = new(0, 1, 0);

    public static XYZ BasisZ { get; } = new(0, 0, 1);

    public double X { get; }

    public double Y { get; }

    public double Z { get; }

    public double GetLength() => Math.Sqrt((X * X) + (Y * Y) + (Z * Z));

    public bool IsZeroLength() => GetLength() < ComparisonTolerance;

    public XYZ Normalize()
    {
        double length = GetLength();
        return length < ComparisonTolerance
            ? throw new InvalidOperationException("Cannot normalize a zero-length XYZ.")
            : this / length;
    }

    public XYZ Negate() => new(-X, -Y, -Z);

    public double DotProduct(XYZ source) => (X * source.X) + (Y * source.Y) + (Z * source.Z);

    public XYZ CrossProduct(XYZ source) => new(
        (Y * source.Z) - (Z * source.Y),
        (Z * source.X) - (X * source.Z),
        (X * source.Y) - (Y * source.X));

    public double DistanceTo(XYZ source) => (this - source).GetLength();

    public static bool IsWithinLengthLimits(XYZ point) =>
        point is not null && double.IsFinite(point.X) && double.IsFinite(point.Y) && double.IsFinite(point.Z);

    public bool IsAlmostEqualTo(XYZ source) => IsAlmostEqualTo(source, ComparisonTolerance);

    public bool IsAlmostEqualTo(XYZ source, double tolerance) => DistanceTo(source) < tolerance;

    public static XYZ operator +(XYZ left, XYZ right) => new(left.X + right.X, left.Y + right.Y, left.Z + right.Z);

    public static XYZ operator -(XYZ left, XYZ right) => new(left.X - right.X, left.Y - right.Y, left.Z - right.Z);

    public static XYZ operator *(XYZ left, double value) => new(left.X * value, left.Y * value, left.Z * value);

    public static XYZ operator *(double value, XYZ right) => right * value;

    public static XYZ operator /(XYZ left, double value) => new(left.X / value, left.Y / value, left.Z / value);

    public bool Equals(XYZ? other) => other is not null && X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);

    public override bool Equals(object? obj) => obj is XYZ other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(X, Y, Z);

    public static bool operator ==(XYZ? left, XYZ? right) => left is null ? right is null : left.Equals(right);

    public static bool operator !=(XYZ? left, XYZ? right) => !(left == right);

    public override string ToString() => $"({X},{Y},{Z})";
}

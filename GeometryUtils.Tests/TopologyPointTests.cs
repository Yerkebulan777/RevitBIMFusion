using GeometryUtils;
using Xunit;

namespace GeometryUtils.Tests;

/// <summary>Тесты <see cref="TopologyPoint"/> — базового вектора, на котором стоит вся геометрия.</summary>
public sealed class TopologyPointTests
{
    [Fact]
    public void Length_PythagoreanVector_Correct()
    {
        Assert.Equal(5.0, new TopologyPoint(3, 4).Length, 9);
    }

    [Fact]
    public void Normalize_UnitVector_ReturnsSame()
    {
        TopologyPoint normalized = new TopologyPoint(1, 0).Normalize();
        Assert.Equal(1.0, normalized.X, 9);
        Assert.Equal(0.0, normalized.Y, 9);
    }

    [Fact]
    public void Normalize_ZeroVector_ReturnsZero()
    {
        TopologyPoint normalized = new TopologyPoint(0, 0).Normalize();
        Assert.Equal(0.0, normalized.X, 9);
        Assert.Equal(0.0, normalized.Y, 9);
    }

    [Fact]
    public void Dot_PerpendicularVectors_IsZero()
    {
        Assert.Equal(0.0, new TopologyPoint(1, 0).Dot(new TopologyPoint(0, 1)), 9);
    }

    [Fact]
    public void Cross_PerpendicularUnitVectors_IsOne()
    {
        Assert.Equal(1.0, new TopologyPoint(1, 0).Cross(new TopologyPoint(0, 1)), 9);
    }

    [Fact]
    public void Operators_AddSubtractScalar_Correct()
    {
        TopologyPoint a = new(1, 2);
        TopologyPoint b = new(3, 4);

        TopologyPoint sum = a + b;
        Assert.Equal(4, sum.X, 9);
        Assert.Equal(6, sum.Y, 9);

        TopologyPoint diff = b - a;
        Assert.Equal(2, diff.X, 9);
        Assert.Equal(2, diff.Y, 9);

        TopologyPoint scaled = a * 3;
        Assert.Equal(3, scaled.X, 9);
        Assert.Equal(6, scaled.Y, 9);
    }

    [Fact]
    public void Equals_SameCoordinates_True()
    {
        // TopologyPoint — struct с Equals, без операторов ==/!=.
        Assert.True(new TopologyPoint(1.5, 2.5).Equals(new TopologyPoint(1.5, 2.5)));
        Assert.True(new TopologyPoint(1, 1).Equals(new TopologyPoint(1, 1)));
        Assert.False(new TopologyPoint(1, 2).Equals(new TopologyPoint(1, 1)));
    }

    [Fact]
    public void DistanceTo_TwoPoints_Correct()
    {
        Assert.Equal(5.0, new TopologyPoint(0, 0).DistanceTo(new TopologyPoint(3, 4)), 9);
    }
}

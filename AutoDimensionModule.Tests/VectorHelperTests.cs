using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class VectorHelperTests
{
    [Fact]
    public void IsParallelAcceptsOppositeDirections() => Assert.True(VectorHelper.IsParallel(new XYZ(1, 0, 0), new XYZ(-1, 0, 0)));

    [Fact]
    public void IsParallelRejectsPerpendicular() => Assert.False(VectorHelper.IsParallel(new XYZ(1, 0, 0), new XYZ(0, 1, 0)));

    [Fact]
    public void CanonicalGridDirectionFlipsNegativeX()
    {
        XYZ canonical = VectorHelper.CanonicalGridDirection(new XYZ(-1, 0, 5));
        Assert.True(canonical.IsAlmostEqualTo(new XYZ(1, 0, 0)));
    }

    [Fact]
    public void CanonicalGridDirectionFlipsNegativeYWhenXIsZero()
    {
        XYZ canonical = VectorHelper.CanonicalGridDirection(new XYZ(0, -1, 0));
        Assert.True(canonical.IsAlmostEqualTo(new XYZ(0, 1, 0)));
    }

    // Z × (+X) = +Y. Наружу −Y — ShiftToward разворачивает нормаль сдвига наружу здания.
    [Fact]
    public void ShiftTowardFlipsWhenFormalNormalPointsInward()
    {
        XYZ outward = VectorHelper.ShiftToward(new XYZ(1, 0, 0), new XYZ(0, -1, 0));

        Assert.Equal(0, outward.X, 9);
        Assert.Equal(-1, outward.Y, 9);
    }

    // Z × (+Y) = -X. Наружу -X — формальная нормаль остаётся.
    [Fact]
    public void ShiftTowardKeepsFormalNormalWhenItPointsOutward()
    {
        XYZ outward = VectorHelper.ShiftToward(new XYZ(0, 1, 0), new XYZ(-1, 0, 0));

        Assert.Equal(-1, outward.X, 9);
        Assert.Equal(0, outward.Y, 9);
    }

    // Нет решения «наружу» — формальный Z × direction, вектор не обнуляется.
    [Fact]
    public void ShiftTowardWithoutHintKeepsFormalNormal()
    {
        XYZ outward = VectorHelper.ShiftToward(new XYZ(1, 0, 0), XYZ.Zero);

        Assert.Equal(0, outward.X, 9);
        Assert.Equal(1, outward.Y, 9);
    }
}

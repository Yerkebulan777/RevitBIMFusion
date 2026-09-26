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
}

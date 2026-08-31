using Autodesk.Revit.DB;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class VectorHelperTests
{
    [Fact]
    public void CalculateCentroidAveragesPoints()
    {
        XYZ centroid = VectorHelper.CalculateCentroid(
        [
            new XYZ(0, 0, 0),
            new XYZ(2, 4, 6),
        ]);

        Assert.Equal(1, centroid.X);
        Assert.Equal(2, centroid.Y);
        Assert.Equal(3, centroid.Z);
    }

    [Fact]
    public void CalculateCentroidOfEmptySequenceIsZero()
    {
        Assert.Equal(XYZ.Zero, VectorHelper.CalculateCentroid([]));
    }

    [Fact]
    public void IsParallelAcceptsOppositeDirections()
    {
        Assert.True(VectorHelper.IsParallel(new XYZ(1, 0, 0), new XYZ(-1, 0, 0)));
    }

    [Fact]
    public void IsParallelRejectsPerpendicular()
    {
        Assert.False(VectorHelper.IsParallel(new XYZ(1, 0, 0), new XYZ(0, 1, 0)));
    }

    [Fact]
    public void AreCoDirectionalRejectsOpposite()
    {
        Assert.False(VectorHelper.AreCoDirectional(new XYZ(1, 0, 0), new XYZ(-1, 0, 0)));
    }

    [Fact]
    public void IsPerpendicularAcceptsOrthogonalAxes()
    {
        Assert.True(VectorHelper.IsPerpendicular(new XYZ(1, 0, 0), new XYZ(0, 1, 0)));
    }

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

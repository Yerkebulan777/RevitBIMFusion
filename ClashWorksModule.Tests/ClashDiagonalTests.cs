using ClashWorksModule.Core;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashDiagonalTests
{
    [Theory]
    [InlineData(899, false)]
    [InlineData(900, false)]
    [InlineData(901, true)]
    public void ChecksDiagonalInOpeningPlaneBeforeClearance(double widthMm, bool exceeds)
    {
        const double feetPerMm = 1.0 / 304.8;
        var body = new Box3D(-2, 3, -5, -2 + widthMm * feetPerMm, 3 + 1200 * feetPerMm, 5);

        Assert.Equal(exceeds, ClashOpeningSizing.ExceedsClashDiagonal(body, feetPerMm));
    }
}

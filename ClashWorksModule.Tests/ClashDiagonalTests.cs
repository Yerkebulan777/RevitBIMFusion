using ClashWorksModule.Core;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashDiagonalTests
{
    [Theory]
    [InlineData(899, 1200, 1500, false)]
    [InlineData(900, 1200, 1500, false)]
    [InlineData(901, 1200, 1500, true)]
    [InlineData(1800, 2400, 3000, false)]
    [InlineData(1801, 2400, 3000, true)]
    public void ChecksDiagonalInOpeningPlane(double widthMm, double heightMm, double maxMm, bool exceeds)
    {
        const double feetPerMm = 1.0 / 304.8;
        var body = new Box3D(-2, 3, -5, -2 + widthMm * feetPerMm, 3 + heightMm * feetPerMm, 5);

        Assert.Equal(exceeds, ClashOpeningSizing.ExceedsDiagonal(body, maxMm, feetPerMm));
    }
}

using ClashWorksModule.Core;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashDiagonalTests
{
    [Theory]
    [InlineData(899, 1200, ClashOpeningSizing.MaxClashDiagonalMm, false)]
    [InlineData(900, 1200, ClashOpeningSizing.MaxClashDiagonalMm, false)]
    [InlineData(901, 1200, ClashOpeningSizing.MaxClashDiagonalMm, true)]
    [InlineData(1800, 2400, ClashOpeningSizing.MaxOpeningDiagonalMm, false)]
    [InlineData(1801, 2400, ClashOpeningSizing.MaxOpeningDiagonalMm, true)]
    public void ChecksDiagonalInOpeningPlane(double widthMm, double heightMm, int maxMm, bool exceeds)
    {
        const double feetPerMm = 1.0 / 304.8;
        var body = new Box3D(-2, 3, -5, -2 + widthMm * feetPerMm, 3 + heightMm * feetPerMm, 5);

        Assert.Equal(exceeds, ClashOpeningSizing.ExceedsDiagonal(body, maxMm, feetPerMm));
    }
}

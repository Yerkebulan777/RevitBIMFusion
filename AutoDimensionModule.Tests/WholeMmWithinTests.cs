using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class WholeMmWithinTests
{
    // Координаты лога −5615 и −6115: в футах зазор чуть больше 500 мм, целыми мм — ровно порог.
    [Fact]
    public void CoordinatesOnTheThresholdCountEvenWhenFeetExceedIt()
    {
        double left = UnitManager.MmToFoot(-5614.6);
        double right = UnitManager.MmToFoot(-6115.4);

        Assert.True(Math.Abs(left - right) > UnitManager.MmToFoot(500));
        Assert.Equal(-5615, UnitManager.FootToWholeMm(left));
        Assert.Equal(-6115, UnitManager.FootToWholeMm(right));
        Assert.True(UnitManager.WholeMmWithin(left, right, 500));
    }

    [Fact]
    public void OneMillimetrePastTheThresholdDoesNotCount()
    {
        double left = UnitManager.MmToFoot(-5615);
        double right = UnitManager.MmToFoot(-6116);

        Assert.False(UnitManager.WholeMmWithin(left, right, 500));
    }
}

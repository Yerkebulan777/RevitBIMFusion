using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

// 08 и 11: длинная перекрывает короткую. Выступ торца ровно 500 мм ещё вложенность.
public class OppositeCoverTests
{
    [Fact]
    public void FiveHundredMillimetresOfStickOutStillCovers()
    {
        double slack = DimensionThresholds.CollinearGapMm;
        double coverMin = UnitManager.MmToFoot(0);
        double coverMax = UnitManager.MmToFoot(4000);
        double stick = UnitManager.MmToFoot(500);

        Assert.True(RoomHoleGridReach.CoversShortLine(coverMin, coverMax, coverMin - stick, coverMax + stick, slack));
    }

    [Fact]
    public void StickOutPastFiveHundredMillimetresDoesNotCover()
    {
        // 7007542 (3450..7540) не закрывает 7007264 (7240..10760): торец торчит на 3220 мм.
        double slack = DimensionThresholds.CollinearGapMm;

        Assert.False(RoomHoleGridReach.CoversShortLine(
            UnitManager.MmToFoot(3450),
            UnitManager.MmToFoot(7540),
            UnitManager.MmToFoot(7240),
            UnitManager.MmToFoot(10760),
            slack));
    }
}

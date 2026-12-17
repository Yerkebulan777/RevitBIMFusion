using ClashWorksModule.Core;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashInstanceSelectionTests
{
    [Fact]
    public void SelectsValveOnReportedFloorAndRejectsAmbiguousOrDistantMatches()
    {
        var point = new Box3D(-7038, 36791, 34359, -7038, 36791, 34359);
        var valve = new Box3D(-7058, 36750, 34339, -7018, 37050, 34379);
        var below = valve with { MinZ = 31039, MaxZ = 31079 };
        var nearby = valve with { MinX = -7000, MaxX = -6960 };

        Assert.Equal(1, ClashSectionBoxMath.PickUniqueInstance(point, [below, valve, nearby], 50));
        Assert.Equal(-1, ClashSectionBoxMath.PickUniqueInstance(point, [below], 50));
        Assert.Equal(-1, ClashSectionBoxMath.PickUniqueInstance(point, [valve, valve, nearby], 50));
        Assert.Equal(0, ClashSectionBoxMath.PickUniqueInstance(point, [nearby], 50));
    }
}

using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomHoleMergeGapTests
{
    [Fact]
    public void HoleMergeGapIsTripleCollinearGap() =>
        Assert.Equal(
            3000.0,
            DimensionThresholds.CollinearGapMm * DimensionThresholds.RoomHoleMergeGapFactor);
}

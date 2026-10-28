using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class StayReasonLogTests
{
    [Theory]
    [InlineData("perp 2470>1250", "offset")]
    [InlineData("along 3620>1000", "gap")]
    [InlineData("axis -24945 [near-wall 5164016 135<500], shift near-wall 5164045 300<500", "wall")]
    [InlineData("upper-bound line-score 1.8<4 g=0.04 + o=0.91", "line-score")]
    [InlineData("pair-score 3.51<4 Rooms=0.5 + Overlap=0.18", "pair-score")]
    public void StayCodeMapsRawRefusalToReason(string why, string code)
        => Assert.Equal(code, RoomLineMerger.StayCode(why));

    [Fact]
    public void NearestMissKeepsOnlyTheNumbers()
    {
        Assert.Equal("2470>1250", RoomLineMerger.NearestMiss("perp 2470>1250").Detail);
        Assert.Equal(1220.0, RoomLineMerger.NearestMiss("perp 2470>1250").Miss);
        Assert.Equal("1.8<4", RoomLineMerger.NearestMiss("upper-bound line-score 1.8<4 g=0.04").Detail);
        Assert.Equal(string.Empty, RoomLineMerger.NearestMiss("axis -24945 [near-wall 5164016 135<500]").Detail);
    }
}

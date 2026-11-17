using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class StayReasonLogTests
{
    [Fact]
    public void ReasonsKeepTheirJournalWording()
    {
        Assert.Equal("par 15deg", StayReason.NotParallel("15").Text);
        Assert.Equal("perp 2470>1250", StayReason.PerpOver("2470", "1250").Text);
        Assert.Equal("along 3620>1000", StayReason.AlongOver("3620", "1000").Text);
        Assert.Equal("axis 150 [near-wall 5 135<500]", StayReason.Axis("150", "near-wall 5 135<500").Text);
        Assert.Equal("shift near-wall 7 0<240", StayReason.Shift("near-wall 7 0<240").Text);
        Assert.Equal("pair-score 3.51<4 Rooms=0.5", StayReason.PairScore("3.51", "4", " Rooms=0.5").Text);
        Assert.Equal("upper-bound line-score 1.8<4 g=0.04 | #1 ; #2", StayReason.LineScore("1.8", "4", " g=0.04").AsUpperBound(" | #1 ; #2").Text);
    }

    [Fact]
    public void CodeNamesTheReasonForTheLineRow()
    {
        (StayKind Kind, string Code)[] expected =
        [
            (StayKind.Perp, "offset"),
            (StayKind.Along, "gap"),
            (StayKind.Axis, "wall"),
            (StayKind.Shift, "wall"),
            (StayKind.PairScore, "pair-score"),
            (StayKind.LineScore, "line-score"),
        ];
        Assert.All(expected, item => Assert.Equal(item.Code, new StayReason(item.Kind, string.Empty).Code));
    }

    [Fact]
    public void MissIsHowFarTheValueIsPastTheLimit()
    {
        StayReason perp = StayReason.PerpOver("2470", "1250");
        Assert.Equal("2470>1250", perp.Detail);
        Assert.Equal(1220.0, perp.Miss);
        Assert.Equal("perp>1250", perp.ThresholdKey);

        StayReason score = StayReason.LineScore("1.8", "4", " g=0.04").AsUpperBound(" | #1");
        Assert.Equal("1.8<4", score.Detail);
        Assert.Equal(2.2, score.Miss, 9);
        Assert.Null(score.ThresholdKey);
    }

    [Fact]
    public void WallReasonsCarryNoNumbers()
    {
        StayReason axis = StayReason.Axis("-24945", "near-wall 5164016 135<500");
        Assert.Equal(string.Empty, axis.Detail);
        Assert.Equal(double.MaxValue, axis.Miss);
    }

    [Fact]
    public void JoinedReasonsKeepTheFirstOnesKindAndMiss()
    {
        StayReason joined = StayReason.Append(StayReason.Append(null, StayReason.Axis("210", "a"), "; "), StayReason.Shift("b"), ", ");
        Assert.Equal("axis 210 [a], shift b", joined.Text);
        Assert.Equal("wall", joined.Code);
        Assert.Equal(StayKind.Axis, joined.Kind);
    }

    [Fact]
    public void OnlyParallelPairsCannotMerge()
    {
        Assert.False(StayReason.NotParallel("15").CanMerge);
        Assert.True(StayReason.PerpOver("2470", "1250").CanMerge);
    }
}

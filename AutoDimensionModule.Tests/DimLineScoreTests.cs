using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimLineScoreTests
{
    private static readonly DimLineScore Base = new(500, 1, 3000, 20);

    [Fact]
    public void EqualLinesTie() =>
        Assert.Equal(0, DimLineScore.Compare(Base, Base));

    [Fact]
    public void MoreBoundaryElementsWins() =>
        Assert.Equal(1, DimLineScore.Compare(Base with { ElementCount = 2 }, Base));

    [Fact]
    public void MissingWallIsNeutral() =>
        Assert.Equal(0, DimLineScore.Compare(Base with { WallGapMm = int.MaxValue }, Base));

    [Fact]
    public void MillimetreLongerTies() =>
        Assert.Equal(0, DimLineScore.Compare(Base with { LengthMm = 3001 }, Base));

    [Fact]
    public void LongerButSmallerRoomBalancesToTie() =>
        Assert.Equal(0, DimLineScore.Compare(Base with { LengthMm = 6000, MaxIsoFtSq = 10 }, Base));

    [Fact]
    public void CombinedParametersOutweighSingleLoss()
    {
        DimLineScore longerLargerRoom = Base with { WallGapMm = 250, LengthMm = 6000, MaxIsoFtSq = 40 };
        Assert.Equal(1, DimLineScore.Compare(longerLargerRoom, Base));
        Assert.Equal(-1, DimLineScore.Compare(Base, longerLargerRoom));
    }

    [Fact]
    public void ZeroParametersDoNotBreakScore() =>
        Assert.Equal(1, DimLineScore.Compare(Base with { ElementCount = 0, WallGapMm = 0, LengthMm = 4000 }, Base with { ElementCount = 0, WallGapMm = 0 }));

    [Fact]
    public void TraceShowsEachShareAndTheMean() =>
        Assert.Equal(
            "#3>#8 holes gap 500/500 0 id 1/1 0 len 6000/3000 +0.50 area 1.9/1.9 0 mean +0.13",
            DimLineScore.Trace(3, 8, "holes", Base with { LengthMm = 6000 }, Base));
}

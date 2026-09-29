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
    public void HigherIdDensityWins() =>
        Assert.Equal(1, DimLineScore.Compare(Base with { References = 2 }, Base));

    [Fact]
    public void SameDensityOnLongerLineTies() =>
        Assert.Equal(0, DimLineScore.Compare(Base with { References = 2, LengthMm = 6000 }, Base));

    [Fact]
    public void MissingWallCountsSlightlyAboveNeighbour()
    {
        DimLineScore noWall = Base with { WallGapMm = int.MaxValue };
        Assert.Equal(1, DimLineScore.Compare(noWall, Base));
        Assert.Equal(-1, DimLineScore.Compare(Base, noWall));
        Assert.Equal(0, DimLineScore.Compare(noWall, noWall));
    }

    [Fact]
    public void MissingWallStillWinsOverSmallGap() =>
        Assert.Equal(1, DimLineScore.Compare(Base with { WallGapMm = int.MaxValue }, Base with { WallGapMm = 5 }));

    [Fact]
    public void LongerLineLosesDensity() =>
        Assert.Equal(-1, DimLineScore.Compare(Base with { LengthMm = 6000 }, Base));

    [Fact]
    public void ShortLineHasHigherRealDensity() =>
        Assert.Equal(1, DimLineScore.Compare(Base with { LengthMm = 300 }, Base with { LengthMm = 1000 }));

    [Fact]
    public void CombinedParametersOutweighSingleLoss()
    {
        DimLineScore denserLargerRoom = Base with { WallGapMm = 250, References = 3, MinIsoFtSq = 40 };
        Assert.Equal(1, DimLineScore.Compare(denserLargerRoom, Base));
        Assert.Equal(-1, DimLineScore.Compare(Base, denserLargerRoom));
    }

    [Fact]
    public void ZeroParametersDoNotBreakScore() =>
        Assert.Equal(1, DimLineScore.Compare(Base with { References = 0, WallGapMm = 0, MinIsoFtSq = 40 }, Base with { References = 0, WallGapMm = 0 }));

    [Fact]
    public void TraceShowsEachShareAndTheMean() =>
        Assert.Equal(
            "#3<#8 holes gap 500/500 0 ref/m 0.17/0.33 -0.50 area 1.9/1.9 0 mean -0.17",
            DimLineScore.Trace(3, 8, "holes", Base with { LengthMm = 6000 }, Base));
}

using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;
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
    public void SameDensityThenLongerLineWins() =>
        Assert.Equal(1, DimLineScore.Compare(Base with { References = 2, LengthMm = 6000 }, Base));

    [Fact]
    public void LengthWithinTieShareStaysTie() =>
        Assert.Equal(0, DimLineScore.Compare(new DimLineScore(500, 21, 4200, 20), new DimLineScore(500, 20, 4000, 20)));

    [Fact]
    public void MissingWallCountsAsFiveMetres()
    {
        DimLineScore noWall = Base with { WallGapMm = DimLineScore.GapMm(int.MaxValue) };
        Assert.Equal(DimLineScore.MissingWallGapMm, noWall.WallGapMm);
        Assert.Equal(1, DimLineScore.Compare(noWall, Base));
        Assert.Equal(-1, DimLineScore.Compare(Base, noWall));
        Assert.Equal(0, DimLineScore.Compare(noWall, noWall));
    }

    [Fact]
    public void WiderWallGapBeatsMissingWall() =>
        Assert.Equal(1, DimLineScore.Compare(Base with { WallGapMm = 6000 }, Base with { WallGapMm = DimLineScore.MissingWallGapMm }));

    [Fact]
    public void MissingRoomAreaIsSquareOfFiveSquareMetres()
    {
        double squareM2 = UnitManager.FootSqToMeterSq(RoomIsoperimetricArea.MissingSquareFtSq);
        Assert.Equal(Math.PI / 4.0 * 5.0, squareM2, precision: 6);
    }

    [Fact]
    public void ScoreOfSubstitutesMissingWallAndMissingRoom()
    {
        DimLineScore scored = DimLineScore.Of(int.MaxValue, 1, 3000, hasRooms: false, minIsoFtSq: 99);
        Assert.Equal(DimLineScore.MissingWallGapMm, scored.WallGapMm);
        Assert.Equal(RoomIsoperimetricArea.MissingSquareFtSq, scored.MinIsoFtSq);
        DimLineScore kept = DimLineScore.Of(400, 1, 3000, hasRooms: true, minIsoFtSq: 12);
        Assert.Equal(400, kept.WallGapMm);
        Assert.Equal(12, kept.MinIsoFtSq);
    }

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
            "#3<#8 opposite gap 500/500 0 ref/m 0.17/0.33 -0.50 area 1.9/1.9 0 len 6000/3000 +0.50 mean -0.17",
            DimLineScore.Trace(3, 8, "opposite", Base with { LengthMm = 6000 }, Base));
}

using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class FaceDuplicatesTests
{
    [Theory]
    [InlineData(29, 1)]
    [InlineData(30, 0)]
    public void FaceCloserThanThirtyMillimetresIsDuplicate(double shiftMm, int faces)
        => Assert.Equal((faces, 0), FaceDuplicates.Count([1000], [1000 + shiftMm]));

    [Fact]
    public void TwoFacesDoNotBothMatchOneNeighbourFace()
        => Assert.Equal((1, 0), FaceDuplicates.Count([1000, 1040], [1020]));

    [Fact]
    public void SegmentNeedsAdjacentDuplicatesOnBothLines()
    {
        // 1000–2000 повторён соседом; 2000–3000 — нет: у соседа между ними грань 2500.
        Assert.Equal((3, 1), FaceDuplicates.Count([1000, 2000, 3000], [1010, 1990, 2500, 3020]));
    }

    [Fact]
    public void ShareIsOneWhenShorterLineRepeatsNeighbour()
    {
        Assert.Equal(1, FaceDuplicates.Share([1000, 2000, 3000], [0, 1005, 2000, 2990, 4000]));
        Assert.Equal(0, FaceDuplicates.Share([1000, 2000], [1500, 2500]));
        Assert.Equal(0, FaceDuplicates.Share([], [1000]));
    }

    [Fact]
    public void PairDuplicatesScaleFromPenaltyToFullRepeat()
    {
        Assert.Equal(1, DimPairScore.DuplicatesShare([1000, 2000, 3000], [0, 1005, 2000, 2990, 4000]));
        Assert.Equal(-1, DimPairScore.DuplicatesShare([1000, 2000], [1500, 2500]));
        Assert.Equal(0, DimPairScore.DuplicatesShare([], [1000]));
        // 1 face of 2 repeated: share = 1/3 -> -1/3.
        Assert.Equal(-1.0 / 3, DimPairScore.DuplicatesShare([1000, 2000], [1005, 2500]), 10);
    }

    [Fact]
    public void PairTotalIncludesDuplicatesExactlyOnce()
    {
        DimPairScore pair = new(0, 0, 0) { Duplicates = 0.75 };

        Assert.Equal(0.75, pair.Total);
        Assert.EndsWith(" + Duplicates=0.75", pair.FormatFactors());
    }
}

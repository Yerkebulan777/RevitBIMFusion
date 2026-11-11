using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

public class FaceDuplicatesTests
{
    // Грани одного элемента: дубль решает только расстояние.
    internal static FaceDuplicates.Placed[] At(params double[] mm) => [.. mm.Select(static x => new FaceDuplicates.Placed(x, default))];

    [Theory]
    [InlineData(14, 1)]
    [InlineData(15, 0)]
    public void FaceCloserThanFifteenMillimetresIsDuplicate(double shiftMm, int faces)
        => Assert.Equal((faces, 0), FaceDuplicates.Count(At(1000), At(1000 + shiftMm)));

    [Fact]
    public void TwoFacesDoNotBothMatchOneNeighbourFace()
        => Assert.Equal((1, 0), FaceDuplicates.Count(At(1000, 1020), At(1010)));

    [Fact]
    public void SegmentNeedsAdjacentDuplicatesOnBothLines()
    {
        // 1000–2000 повторён соседом; 2000–3000 — нет: у соседа между ними грань 2500.
        Assert.Equal((3, 1), FaceDuplicates.Count(At(1000, 2000, 3000), At(1010, 1990, 2500, 3010)));
    }

    [Fact]
    public void ShareIsOneWhenShorterLineRepeatsNeighbour()
    {
        Assert.Equal(1, FaceDuplicates.Share(At(1000, 2000, 3000), At(0, 1005, 2000, 2990, 4000)));
        Assert.Equal(0, FaceDuplicates.Share(At(1000, 2000), At(1500, 2500)));
        Assert.Equal(0, FaceDuplicates.Share(At(), At(1000)));
    }

    [Fact]
    public void PairDuplicatesScaleFromPenaltyToFullRepeat()
    {
        Assert.Equal(1, DimPairScore.DuplicatesShare(At(1000, 2000, 3000), At(0, 1005, 2000, 2990, 4000)));
        Assert.Equal(-1, DimPairScore.DuplicatesShare(At(1000, 2000), At(1500, 2500)));
        Assert.Equal(0, DimPairScore.DuplicatesShare(At(), At(1000)));
        // 1 face of 2 repeated: share = 1/3 -> -1/3.
        Assert.Equal(-1.0 / 3, DimPairScore.DuplicatesShare(At(1000, 2000), At(1005, 2500)), 10);
    }

    [Fact]
    public void PairTotalIncludesDuplicatesExactlyOnce()
    {
        DimPairScore pair = new(0, 0) { Duplicates = 0.75 };

        Assert.Equal(0.75, pair.Total);
        Assert.Contains(" + Duplicates=0.75", pair.FormatFactors());
    }

    [Theory]
    [InlineData(1, 3, 1, 3, false, 1)]
    [InlineData(1, 3, 2, 3, false, 0)]
    [InlineData(1, 4, 2, 4, false, 1)]
    [InlineData(1, 4, 2, 5, true, 1)]
    [InlineData(1, 3, 2, 4, false, 0)]
    [InlineData(1, 3, 2, 5, true, 0)]
    // Вес: 3 Brickwork, 4 Auxiliary, 5 Invisible; ось Grid считается Auxiliary.
    public void DuplicateNeedsSameElementOrBothAuxiliary(long leftHost, int leftWeight, long rightHost, int rightWeight, bool rightIsGrid, int faces)
    {
        WitnessFact left = new(1000, -100, 100, leftHost, WitnessHost.Crossing) { Weight = (BoundaryWeight)leftWeight };
        WitnessFact right = new(1010, -100, 100, rightHost, rightIsGrid ? WitnessHost.Grid : WitnessHost.Crossing) { Weight = (BoundaryWeight)rightWeight };

        Assert.Equal((faces, 0), FaceDuplicates.Count([left], [right]));
    }

    [Theory]
    [InlineData(3, 3, 0)]
    [InlineData(4, 4, 1)]
    [InlineData(3, 4, 0)]
    public void PositionMatchOfDifferentElementsNeedsBothAuxiliary(int firstWeight, int secondWeight, int matches)
    {
        FaceDuplicates.Owner[] first = [new(1, (BoundaryWeight)firstWeight)];
        FaceDuplicates.Owner[] second = [new(2, (BoundaryWeight)secondWeight)];

        Assert.Equal(matches, FaceDuplicates.MatchFaces(["a"], [1000], ["b"], [1010], first, second).Count());
    }

    [Fact]
    public void PositionMatchOfSameElementIgnoresWeight()
        => Assert.Single(FaceDuplicates.MatchFaces(["a"], [1000], ["b"], [1010], [new(7, BoundaryWeight.Brickwork)], [new(7, BoundaryWeight.Brickwork)]));

    [Fact]
    public void UnknownOwnerPairsWithAnyFace()
        => Assert.Single(FaceDuplicates.MatchFaces(["a"], [1000], ["b"], [1010], [new(1, BoundaryWeight.Brickwork)], []));

    [Fact]
    public void OwnersMustBeOnePerFace()
        => Assert.Throws<ArgumentException>(() => FaceDuplicates.MatchFaces(
            ["a", "b"], [1000, 2000], ["c"], [1010], [new(1, BoundaryWeight.Brickwork)], [new(1, BoundaryWeight.Brickwork)]).Count());

    [Fact]
    public void LineDuplicatesShareSkipsDifferentBrickworkElements()
    {
        FaceDuplicates.Placed[] left = [new(1000, new(1, BoundaryWeight.Brickwork)), new(2000, new(2, BoundaryWeight.Brickwork))];
        FaceDuplicates.Placed[] sameWalls = [new(1010, new(1, BoundaryWeight.Brickwork)), new(2010, new(2, BoundaryWeight.Brickwork))];
        FaceDuplicates.Placed[] otherWalls = [new(1010, new(3, BoundaryWeight.Brickwork)), new(2010, new(4, BoundaryWeight.Brickwork))];

        Assert.Equal(1, DimPairScore.DuplicatesShare(left, sameWalls));
        Assert.Equal(-1, DimPairScore.DuplicatesShare(left, otherWalls));
    }
}

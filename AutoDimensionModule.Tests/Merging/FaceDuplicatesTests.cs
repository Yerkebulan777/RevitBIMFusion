using AutoDimensionModule.Lines;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Selection;
using Xunit;

namespace AutoDimensionModule.Tests;

public class FaceDuplicatesTests
{
    // Геометрический дубль: решает только расстояние вдоль оси.
    internal static FaceDuplicates.Placed[] At(params double[] mm) => [.. mm.Select(static x => new FaceDuplicates.Placed(x, default))];

    [Theory]
    [InlineData(50, 1)]
    [InlineData(50.01, 0)]
    public void FaceWithinFiftyMillimetresIsDuplicate(double shiftMm, int faces)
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

        Assert.Equal(0.75 / 9, pair.Total, 9);
        Assert.Contains(" + Duplicates=0.75", pair.FormatFactors());
    }

    [Theory]
    [InlineData(1, 3, 1, 3, false, 1)]
    [InlineData(1, 3, 2, 3, false, 0)]
    [InlineData(1, 4, 2, 4, false, 1)]
    [InlineData(1, 4, 2, 5, true, 1)]
    [InlineData(1, 3, 2, 4, false, 1)]
    [InlineData(1, 3, 2, 5, true, 1)]
    [InlineData(1, 2, 1, 3, false, 1)]
    // Вес: 2 RoomHole, 3 Brickwork, 4 Auxiliary, 5 Invisible; ось Grid считается Auxiliary.
    // Одинаковый вес выше Auxiliary сравнивается по Id хоста; разный вес, Auxiliary (и Grid) — геометрически.
    public void StrongHostIsComparedByIdAndAuxiliaryGeometrically(long leftHost, int leftWeight, long rightHost, int rightWeight, bool rightIsGrid, int faces)
    {
        WitnessFact left = new(1000, -100, 100, leftHost, WitnessHost.Crossing) { Weight = (BoundaryWeight)leftWeight };
        WitnessFact right = new(1010, -100, 100, rightHost, rightIsGrid ? WitnessHost.Grid : WitnessHost.Crossing) { Weight = (BoundaryWeight)rightWeight };

        Assert.Equal((faces, 0), FaceDuplicates.Count([left], [right]));
    }

    [Theory]
    [InlineData(30, 1)]
    [InlineData(30.01, 0)]
    public void SameStrongHostIsDuplicateWithinThirtyMillimetres(double shiftMm, int faces)
    {
        FaceDuplicates.Placed[] left = [new(1000, new(1, BoundaryWeight.Brickwork))];
        FaceDuplicates.Placed[] right = [new(1000 + shiftMm, new(1, BoundaryWeight.Brickwork))];
        Assert.Equal((faces, 0), FaceDuplicates.Count(left, right));
    }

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

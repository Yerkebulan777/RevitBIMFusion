using Autodesk.Revit.DB;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;
using static AutoDimensionModule.Tests.TestUnits;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class OwnWallScoreTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(150, 1)]
    [InlineData(487.5, 0.5)]
    [InlineData(825, 0)]
    [InlineData(1162.5, -0.5)]
    [InlineData(1500, -1)]
    [InlineData(5000, -1)]
    public void DistanceFallsLinearlyBetweenLimits(double gapMm, double expected)
        => Assert.Equal(expected, DimLineScore.OwnWallShare(gapMm), 9);

    [Fact]
    public void OnlyOwnParallelAxesCountAndTheFarthestWins()
    {
        DimLine line = new(XYZ.BasisX, XYZ.BasisY, 0, 10, Mm(300), [])
        {
            OwnBoundaryElementIds = [new ElementId(1), new ElementId(2)],
            Adopted = new Dictionary<long, string> { [3] = "reach" },
        };
        PlanWallAxes.Axis[] walls =
        [
            new(new XYZ(0, Mm(600), 0), XYZ.BasisX, 10, Mm(200), 1),
            new(new XYZ(0, Mm(975), 0), new XYZ(-1, 0, 0), 10, 0, 3),
            new(new XYZ(0, Mm(10000), 0), XYZ.BasisY, 10, 0, 2),
            new(new XYZ(0, Mm(10000), 0), XYZ.BasisX, 10, 0, 4),
        ];
        Assert.Equal(2d / 9, RoomMergePair.FindFarthestOwnWallGap(line, walls.ToLookup(wall => wall.HostId)) ?? 0, 9);
        // Only a perpendicular own wall: nothing to be far from, full bonus.
        Assert.Equal(1, RoomMergePair.FindFarthestOwnWallGap(line, walls.Where(wall => wall.HostId == 2).ToLookup(wall => wall.HostId)));
        Assert.Null(RoomMergePair.FindFarthestOwnWallGap(line, Array.Empty<PlanWallAxes.Axis>().ToLookup(wall => wall.HostId)));
        PlanWallAxes.Axis[] diagonal = [new(XYZ.Zero, new XYZ(1, 1, 0).Normalize(), 10, 0, 2)];
        Assert.Null(RoomMergePair.FindFarthestOwnWallGap(line, diagonal.ToLookup(wall => wall.HostId)));
        DimLine flipped = line with { ShiftNormal = new XYZ(0, -1, 0), PerpOffset = -line.PerpOffset };
        Assert.Equal(2d / 9, RoomMergePair.FindFarthestOwnWallGap(flipped, walls.ToLookup(wall => wall.HostId)) ?? 0, 9);
    }

    [Fact]
    public void GapAndOwnWallContributeSeparatelyAndWithoutWallsOwnWallIsZero()
    {
        var withOwn = new DimLineScore(1, 0, CoefficientContractTests.NeutralStepMm, CollisionCount: 0) { OwnWall = -0.5 };
        Assert.Equal(0.5 / 9, withOwn.Total, 9);
        Assert.Contains("own=-0.5", withOwn.FormatFactors());
        Assert.Contains("gap=1", withOwn.FormatFactors());
        var withoutOwn = withOwn with { OwnWall = null };
        Assert.Equal(1.0 / 9, withoutOwn.Total, 9);
        Assert.Contains("own=0", withoutOwn.FormatFactors());
        Assert.Contains("gap=1", withoutOwn.FormatFactors());
    }

    [Fact]
    public void MergeUsesTheFinalAxisForOwnWallBonus()
    {
        using var pairMin = new PairMinScoreScope();
        DimLine first = new(XYZ.BasisX, XYZ.BasisY, 0, Mm(1000), 0, [])
        {
            TraceId = 1,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(1)],
        };
        DimLine second = first with { TraceId = 2, PerpOffset = Mm(100), AlongMin = Mm(1000), AlongMax = Mm(2000) };
        const double initialGapMm = 300;
        PlanWallAxes.Axis wall = new(new XYZ(0, Mm(initialGapMm), 0), XYZ.BasisX, Mm(2000), 0, 1);
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [wall], [], new TraceIds());
        DimLineJournal.Lines.Clear();

        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], context));
        double wallOffsetFt = wall.Start.DotProduct(merged.ShiftNormal);
        double signedGapFt = wallOffsetFt - merged.PerpOffset;
        double gapFt = Math.Abs(signedGapFt);
        double gapMm = UnitManager.FootToWholeMm(gapFt);
        double expectedScore = DimLineScore.OwnWallShare(gapMm);
        double actualScore = merged.Score?.OwnWall ?? double.NaN;

        Assert.NotEqual(initialGapMm, gapMm);
        Assert.Equal(expectedScore, actualScore, 9);
    }
    [Theory]
    [InlineData(600, 6000, 3300, 0)]
    [InlineData(600, 600, 600, 1)]
    [InlineData(600, 600, 601, -1)]
    [InlineData(600, 300, 601, -1)]
    public void DistanceUsesSettingsAndHandlesCollapsedRange(double best, double penalty, double gap, double expected)
    {
        double oldBest = DimensionThresholds.PairOwnWallBestGapMm;
        double oldPenalty = DimensionThresholds.PairOwnWallPenaltyGapMm;
        try
        {
            DimensionThresholds.PairOwnWallBestGapMm = best;
            DimensionThresholds.PairOwnWallPenaltyGapMm = penalty;
            Assert.Equal(expected, DimLineScore.OwnWallShare(gap), 9);
        }
        finally
        {
            DimensionThresholds.PairOwnWallBestGapMm = oldBest;
            DimensionThresholds.PairOwnWallPenaltyGapMm = oldPenalty;
        }
    }

    [Theory]
    [InlineData(0, 825, 4d / 9)] // -300 mm and +525 mm across the line at y=300: the farthest wall is 525 mm away, not the 825 mm span.
    [InlineData(150, 300, 1)] // One wall is on the line and the other is 150 mm away.
    [InlineData(450, 975, 2d / 9)] // Both walls are on the same side and the farthest is 675 mm away.
    public void WallsOnOppositeSidesMeasureFarthestWallNotSpan(double firstWallMm, double secondWallMm, double expectedScore)
    {
        DimLine line = new(XYZ.BasisX, XYZ.BasisY, 0, 10, Mm(300), [])
        {
            OwnBoundaryElementIds = [new ElementId(1), new ElementId(2)],
        };
        PlanWallAxes.Axis[] walls =
        [
            new(new XYZ(0, Mm(firstWallMm), 0), XYZ.BasisX, 10, 0, 1),
            new(new XYZ(0, Mm(secondWallMm), 0), XYZ.BasisX, 10, 0, 2),
        ];

        Assert.Equal(expectedScore, RoomMergePair.FindFarthestOwnWallGap(line, walls.ToLookup(wall => wall.HostId)) ?? double.NaN, 9);
    }

    [Fact]
    public void AuxiliaryWallsDoNotParticipateInOwnWallScore()
    {
        DimLine line = new(XYZ.BasisX, XYZ.BasisY, 0, 10, Mm(300), [])
        {
            OwnBoundaryElementIds = [new ElementId(1), new ElementId(2)],
        };
        PlanWallAxes.Axis auxOnly = new(new XYZ(0, Mm(600), 0), XYZ.BasisX, 10, 0, 1) { IsAuxiliary = true };
        Assert.Null(RoomMergePair.FindFarthestOwnWallGap(line, new[] { auxOnly }.ToLookup(wall => wall.HostId)));

        PlanWallAxes.Axis auxOpposite = new(new XYZ(0, Mm(-1000), 0), XYZ.BasisX, 10, 0, 1) { IsAuxiliary = true };
        PlanWallAxes.Axis main = new(new XYZ(0, Mm(450), 0), XYZ.BasisX, 10, 0, 2);
        double? score = RoomMergePair.FindFarthestOwnWallGap(line, new[] { auxOpposite, main }.ToLookup(wall => wall.HostId));
        Assert.Equal(DimLineScore.OwnWallShare(150), score ?? double.NaN, 9);
    }
}

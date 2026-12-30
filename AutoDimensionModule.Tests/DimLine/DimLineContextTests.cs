using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimLineContextTests
{
    private const long ParallelHost = 10;
    private const long PerpHost = 20;
    private const long ThickHost = 30;
    private const long CurtainHost = 40;

    [Fact]
    public void OwnTakesWallAxesAndZeroWidthGapWalls()
    {
        DimLineContext context = Context(
            wallAxes: [Wall(ParallelHost)],
            gapWalls: [Wall(ThickHost) with { HalfWidth = 0.5 }, Wall(CurtainHost)]);

        Assert.True(context.Own.Contains(ParallelHost));
        Assert.True(context.Own.Contains(CurtainHost));
        Assert.False(context.Own.Contains(ThickHost));
    }

    [Fact]
    public void FreshStripsParallelWallBeforeScore()
    {
        DimLineContext context = Context(wallAxes: [Wall(ParallelHost), PerpWall(PerpHost)], gapWalls: []);
        DimLine line = PerpendicularOnlyLine();

        DimLine settled = context.ResolveBoundarySources(line);
        DimLine fresh = context.PrepareAndScoreLine(line);

        Assert.Equal([PerpHost], Ids(settled));
        Assert.Null(settled.Score);
        Assert.Equal([PerpHost], Ids(fresh));
        Assert.NotNull(fresh.Score);
    }

    [Fact]
    public void FreshMeasuresGapAgainstGapWallsOnly()
    {
        DimLine line = PerpendicularOnlyLine() with { PerpendicularOnly = false, OwnBoundaryElementIds = [] };

        DimLine reachOnly = Context(wallAxes: [Wall(ParallelHost)], gapWalls: []).PrepareAndScoreLine(line);
        DimLine gapWall = Context(wallAxes: [], gapWalls: [Wall(ParallelHost)]).PrepareAndScoreLine(line);

        Assert.Equal(int.MaxValue, reachOnly.WallAxisGapMm);
        Assert.Equal(500, gapWall.WallAxisGapMm);
    }

    [Fact]
    public void EnsureScoredFillsMissingScoreOnly()
    {
        DimLineContext context = Context(wallAxes: [], gapWalls: []);
        DimLine line = PerpendicularOnlyLine();
        DimLine scored = line.WithScore([], 0);

        Assert.NotNull(context.EnsureScored(line).Score);
        Assert.Same(scored, context.EnsureScored(scored));
    }

    [Fact]
    public void EnsureScoredMeasuresGapAheadOfShiftNormal()
    {
        DimLine line = PerpendicularOnlyLine();

        DimLine free = Context(wallAxes: [], gapWalls: []).EnsureScored(line);
        DimLine blocked = Context(wallAxes: [], gapWalls: [Wall(ParallelHost)]).EnsureScored(line);

        Assert.Equal(1, free.Score!.Value.Gap, 9);
        Assert.Equal(500, blocked.ScoreGapMm);
        Assert.Equal(DimLineScore.GapShare(500), blocked.Score!.Value.Gap, 9);
    }

    [Fact]
    public void KnownFacesReachTheMeasurerAsGivenAndAreNeverRecollected()
    {
        var counter = new DimensionReferenceCounter { Faces = _ => throw new InvalidOperationException("Known faces must not be recollected.") };
        var context = new DimLineContext(new View(), counter, [], [], new TraceIds());
        DimLineMeasurement.Face[] faces = [new([new XYZ(0, 0, 0)], 1, WitnessHost.Crossing), new([new XYZ(UnitManager.MmToFoot(2000), 0, 0)], 2, WitnessHost.Crossing)];

        DimLine scored = context.ScoreWithKnownFaces(PerpendicularOnlyLine(), faces, resolveBoundarySources: false);

        Assert.Same(faces, Assert.Single(counter.SuppliedFaces));
        Assert.NotNull(scored.Score);
        Assert.Equal(DimLineScore.GapShare(scored.ScoreGapMm), scored.Score!.Value.Gap, 9);
    }

    [Fact]
    public void KnownFaceScoreResolvesBoundarySourcesOnlyWhenAsked()
    {
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [Wall(ParallelHost), PerpWall(PerpHost)], [], new TraceIds());
        DimLineMeasurement.Face[] faces = [new([new XYZ(0, 0, 0)], 1, WitnessHost.Crossing)];

        DimLine kept = context.ScoreWithKnownFaces(PerpendicularOnlyLine(), faces, resolveBoundarySources: false);
        DimLine resolved = context.ScoreWithKnownFaces(PerpendicularOnlyLine(), faces, resolveBoundarySources: true);

        Assert.Equal([ParallelHost, PerpHost], Ids(kept));
        Assert.Equal([PerpHost], Ids(resolved));
    }

    [Fact]
    public void BoundaryMutationsResetStaleScore()
    {
        DimLineContext context = Context(wallAxes: [Wall(ParallelHost), PerpWall(PerpHost)], gapWalls: []);
        DimLine scored = context.PrepareAndScoreLine(PerpendicularOnlyLine());

        Assert.NotNull(scored.Score);
        Assert.Null(scored.KeepBoundaryIds(static raw => raw != PerpHost).Score);       // ids dropped
        Assert.Null(scored.WithAdopted([new ElementId(99)], "crossing").Score);         // ids added
        Assert.Same(scored, scored.KeepBoundaryIds(static _ => true));                  // nothing dropped keeps the score
        Assert.Same(scored, scored.WithAdopted([new ElementId(PerpHost)], "known"));    // already known keeps the score
        Assert.Same(scored, context.ResolveBoundarySources(scored));                    // resolved twice keeps the score

        // A scored line that acquires an unresolved id loses its Score at the resolve boundary instead of carrying it into DimStep.Dimensions.
        DimLine stale = scored with { OwnBoundaryElementIds = [new ElementId(ParallelHost), new ElementId(PerpHost)] };
        Assert.NotNull(stale.Score);
        DimLine resolved = context.ResolveBoundarySources(stale);
        Assert.Null(resolved.Score);
        Assert.Equal([PerpHost], Ids(resolved));

        // A re-elected weight feeds Mass: the stale score goes with it.
        DimLine weighted = PerpendicularOnlyLine() with
        {
            OwnBoundaryElementIds = [new ElementId(PerpHost)],
            Weight = BoundaryWeight.Auxiliary,
            ElementWeights = new Dictionary<long, BoundaryWeightVote> { [PerpHost] = new(BoundaryWeight.Auxiliary, "test") },
        };
        DimLine stable = context.PrepareAndScoreLine(weighted);
        DimLine flipped = stable with
        {
            ElementWeights = new Dictionary<long, BoundaryWeightVote> { [PerpHost] = new(BoundaryWeight.Brickwork, "test") },
        };
        DimLine reelected = context.ResolveBoundarySources(flipped);
        Assert.Null(reelected.Score);
        Assert.Equal(BoundaryWeight.Brickwork, reelected.Weight);
    }

    [Fact]
    public void RefreshCrowdingKeepsInputOrderAndMatchesCrowdingAgainstGapObstacles()
    {
        DimLineContext context = Context(wallAxes: [], gapWalls: [Wall(ThickHost)]);
        DimLine first = context.PrepareAndScoreLine(PerpendicularOnlyLine() with { TraceId = 1 });
        DimLine second = context.PrepareAndScoreLine(PerpendicularOnlyLine() with { TraceId = 2, PerpOffset = UnitManager.MmToFoot(300) });
        DimLine[] input = [second, first];

        List<DimLine> refreshed = context.RefreshCrowding(input);
        List<DimLine> expected = DimLineCrowding.RecalculateCrowdingAndCrossings(input, context.GapObstacles);

        Assert.Equal([2, 1], refreshed.Select(static line => line.TraceId));
        Assert.Equal(expected.Select(static line => line.Score!.Value.Crowding), refreshed.Select(static line => line.Score!.Value.Crowding));
    }

    [Fact]
    public void MergeRefreshMatchesFullRefreshForRemovedAndAddedObstacles()
    {
        DimLineContext context = Context(wallAxes: [], gapWalls: []);
        DimLine horizontal = PlainLine(1, new XYZ(1, 0, 0), new XYZ(0, 1, 0), 0, 4000, 0);
        DimLine crossing = PlainLine(2, new XYZ(0, 1, 0), new XYZ(-1, 0, 0), -1000, 1000, -2000);
        DimLine parallel = horizontal with { TraceId = 3, PerpOffset = UnitManager.MmToFoot(500) };
        DimLine far = PlainLine(4, new XYZ(1, 0, 0), new XYZ(0, 1, 0), 8000, 9000, 0);
        foreach (DimLine obstacle in new[] { crossing, parallel })
        {
            List<DimLine> before = context.Score([horizontal, obstacle, far]);
            DimLine moved = context.PrepareAndScoreLine(far with { TraceId = 5, PerpOffset = 1 });
            List<DimLine> after = context.RefreshCrowding([before[0], moved], [before[1], before[2]], moved);
            Assert.NotEqual(before[0].Score, after[0].Score);
            Assert.Equal(context.RefreshCrowding([before[0], moved])[0].Score, after[0].Score);
            List<DimLine> restored = context.RefreshCrowding([after[0], before[1]], [moved], before[1]);
            Assert.Equal(before[0].Score, restored[0].Score);
        }
    }

    [Fact]
    public void RescoreAfterSetChangeMatchesScoreFromScratch()
    {
        DimLineContext context = Context(wallAxes: [], gapWalls: []);
        DimLine horizontal = PlainLine(1, new XYZ(1, 0, 0), new XYZ(0, 1, 0), 0, 4000, 0);
        DimLine crossing = PlainLine(2, new XYZ(0, 1, 0), new XYZ(-1, 0, 0), -1000, 1000, -2000);

        List<DimLine> both = context.Score([horizontal, crossing]);
        List<DimLine> survivor = context.Rescore([both[0]]);
        List<DimLine> fresh = context.Score([horizontal]);

        Assert.Equal(1, both[0].Score!.Value.LineCrossings);
        Assert.NotEqual(both[0].Score!.Value.Crowding, survivor[0].Score!.Value.Crowding);
        Assert.Equal(fresh[0].Score!.Value.Gap, survivor[0].Score!.Value.Gap, 9);
        Assert.Equal(fresh[0].Score!.Value.Crowding, survivor[0].Score!.Value.Crowding, 9);
        Assert.Equal(fresh[0].Score!.Value.LineCrossings, survivor[0].Score!.Value.LineCrossings);
        Assert.Equal([1], survivor.Select(static line => line.TraceId));
    }

    [Fact]
    public void RescoreGivesUnscoredLinesOnlyWallAxisGaps()
    {
        DimLineContext context = Context(wallAxes: [], gapWalls: [Wall(ParallelHost)]);
        DimLine scored = context.PrepareAndScoreLine(PerpendicularOnlyLine() with { TraceId = 1 });
        DimLine unscored = PlainLine(2, new XYZ(1, 0, 0), new XYZ(0, 1, 0), 0, 2000, 0);

        List<DimLine> rescored = context.Rescore([scored, unscored]);

        Assert.NotNull(rescored[0].Score);
        Assert.Null(rescored[1].Score);
        Assert.Equal(500, rescored[1].WallAxisGapMm);
        Assert.Equal(500, rescored[1].ScoreGapMm);
        Assert.Equal([1, 2], rescored.Select(static line => line.TraceId));
    }

    private static DimLineContext Context(PlanWallAxes.Axis[] wallAxes, PlanWallAxes.Axis[] gapWalls)
        => new(new View(), new DimensionReferenceCounter(), wallAxes, gapWalls, new TraceIds());

    private static PlanWallAxes.Axis Wall(long host)
        => new(new XYZ(0, UnitManager.MmToFoot(500), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(3000), 0, host);

    private static PlanWallAxes.Axis PerpWall(long host)
        => new(new XYZ(UnitManager.MmToFoot(1000), 0, 0), new XYZ(0, 1, 0), UnitManager.MmToFoot(3000), 0, host);

    private static DimLine PerpendicularOnlyLine()
        => new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), 0, UnitManager.MmToFoot(2000), 0, [])
        {
            TraceId = 1,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(ParallelHost), new ElementId(PerpHost)],
            PerpendicularOnly = true,
        };

    private static DimLine PlainLine(int traceId, XYZ direction, XYZ normal, double along0Mm, double along1Mm, double perpMm)
        => new(direction, normal, UnitManager.MmToFoot(along0Mm), UnitManager.MmToFoot(along1Mm), UnitManager.MmToFoot(perpMm), [])
        {
            TraceId = traceId,
            Weight = BoundaryWeight.Brickwork,
        };

    private static long[] Ids(DimLine line)
        => [.. line.BoundaryElementIds.Select(ElementIdHelper.GetRaw).OrderBy(static id => id)];
}

using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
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
        Assert.True(context.ById.Contains(ThickHost));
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

    private static long[] Ids(DimLine line)
        => [.. line.BoundaryElementIds.Select(ElementIdHelper.GetRaw).OrderBy(static id => id)];
}

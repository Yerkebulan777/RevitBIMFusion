using Autodesk.Revit.DB;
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

    // Свои стены — оси вида и прямой витраж (полутолщина 0) из стен зазора; толстая стена зазора не своя.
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

    // Снятие параллельной стены идёт до замеров: своих параллельных у линии уже нет (OwnWallMeanMm null, иначе ~500 мм).
    [Fact]
    public void FreshStripsParallelWallBeforeScore()
    {
        DimLineContext context = Context(wallAxes: [Wall(ParallelHost), PerpWall(PerpHost)], gapWalls: []);
        DimLine line = PerpendicularOnlyLine();

        DimLine settled = context.Settle(line);
        DimLine fresh = context.Fresh(line);

        Assert.Equal([PerpHost], Ids(settled));
        Assert.Null(settled.Score);
        Assert.Equal([PerpHost], Ids(fresh));
        Assert.Contains(ParallelHost, fresh.StrippedIds);
        Assert.Null(fresh.OwnWallMeanMm);
        Assert.NotNull(fresh.Score);
    }

    // Зазор меряется по стенам зазора: ось дотягивания на том же месте зазора не даёт.
    [Fact]
    public void FreshMeasuresGapAgainstGapWallsOnly()
    {
        DimLine line = PerpendicularOnlyLine() with { PerpendicularOnly = false, OwnBoundaryElementIds = [] };

        DimLine reachOnly = Context(wallAxes: [Wall(ParallelHost)], gapWalls: []).Fresh(line);
        DimLine gapWall = Context(wallAxes: [], gapWalls: [Wall(ParallelHost)]).Fresh(line);

        Assert.Equal(int.MaxValue, reachOnly.WallAxisGapMm);
        Assert.Equal(500, gapWall.WallAxisGapMm);
    }

    // Выход конвейера: без счёта — считается, готовый счёт не пересчитывается.
    [Fact]
    public void EnsureScoredFillsMissingScoreOnly()
    {
        DimLineContext context = Context(wallAxes: [], gapWalls: []);
        DimLine line = PerpendicularOnlyLine();
        DimLine scored = line.WithScore([], 0);

        Assert.NotNull(context.EnsureScored(line).Score);
        Assert.Same(scored, context.EnsureScored(scored));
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

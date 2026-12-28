using System.Diagnostics;
using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;
using Xunit.Abstractions;

namespace AutoDimensionModule.Tests;

// Scoring fixture for a dense plan with many lines and walls.
public sealed class DimLineCrowdingPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void MeasureCrowdingOnDensePlan()
    {
        const int count = 150;
        const double lengthMm = 10000;
        DimLine[] lines = new DimLine[count];
        PlanWallAxes.Axis[] walls = new PlanWallAxes.Axis[count * 2];
        for (int i = 0; i < count; i++)
        {
            double perpMm = i * 700;
            lines[i] = Line(i + 1, 0, lengthMm, perpMm, i + 1);
            walls[i * 2] = Wall(i + 1, perpMm, 0);
            walls[(i * 2) + 1] = Wall(100000 + i, perpMm + 400 + (400 * (i % 5)), 100);
        }

        var watch = Stopwatch.StartNew();
        double sum = 0;
        foreach (DimLine line in lines)
        {
        IGapObstacles obstacles = new AxisObstacleList(walls);
            sum += DimLineCrowding.Measure(line, lines, obstacles);
        }

        watch.Stop();
        output.WriteLine($"crowding lines={count} walls={walls.Length} elapsed={watch.Elapsed.TotalMilliseconds:F1}ms");

        Assert.InRange(sum / count, -1, 1);
        Assert.Equal(87.111111111, sum, 3);
    }

    [Fact]
    public void FullRefreshOnSeparatedGroupsMatchesAllPairs()
    {
        DimLine[] lines = [.. Enumerable.Range(0, 300).Select(i =>
            Line(i + 1, i / 10 * 20000, i / 10 * 20000 + 10000, i % 10 * 700, i + 1) with { ScoreGapMm = 3000 })];

        List<DimLine> Scan() => [.. lines.Select(line => DimLineCrowding.RecalculateCrowdingAndCrossings(line, lines, new AxisObstacleList([])))];
        List<DimLine> Indexed() => DimLineCrowding.RecalculateCrowdingAndCrossings(lines, new AxisObstacleList([]));
        Assert.Equal(Scan().Select(line => line.Score), Indexed().Select(line => line.Score));

        foreach (Func<List<DimLine>> refresh in new Func<List<DimLine>>[] { Scan, Indexed })
        {
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 5; i++)
            {
                refresh();
            }

            output.WriteLine($"300 lines, five refreshes, {refresh.Method.Name}: {watch.Elapsed.TotalMilliseconds:F1} ms");
        }
    }

    private static DimLine Line(int trace, double along0Mm, double along1Mm, double perpMm, long host)
        => new(XYZ.BasisX, XYZ.BasisY, UnitManager.MmToFoot(along0Mm), UnitManager.MmToFoot(along1Mm), UnitManager.MmToFoot(perpMm), [])
        {
            TraceId = trace,
            OwnBoundaryElementIds = [new ElementId(host)],
            Score = Core.DimLineScore.Calculate(3000, [20], new(double.PositiveInfinity, 0)),
        };

    private static PlanWallAxes.Axis Wall(long hostId, double yMm, double halfWidthMm)
        => new(new XYZ(0, UnitManager.MmToFoot(yMm), 0), XYZ.BasisX, UnitManager.MmToFoot(10000), UnitManager.MmToFoot(halfWidthMm), hostId);
}

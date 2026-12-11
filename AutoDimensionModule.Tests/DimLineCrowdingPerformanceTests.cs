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
            sum += DimLineCrowding.Measure(line, lines, walls);
        }

        watch.Stop();
        output.WriteLine($"crowding lines={count} walls={walls.Length} elapsed={watch.Elapsed.TotalMilliseconds:F1}ms");

        Assert.InRange(sum / count, -1, 1);
        Assert.Equal(24.222222222, sum, 3);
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

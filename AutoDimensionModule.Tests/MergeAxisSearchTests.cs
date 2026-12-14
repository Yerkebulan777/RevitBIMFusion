using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;
using static AutoDimensionModule.Tests.TestUnits;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class MergeAxisSearchTests
{
    [Fact]
    public void ThreeFurtherAttemptsIncludeMissesAndNeverRestart()
    {
        var budget = new MergeAxisBudget();
        for (int i = 0; i < 15; i++)
        {
            budget.Record(2.999);
        }

        budget.Record(3);
        budget.Record(null);
        budget.Record(4.5);
        Assert.False(budget.Done);
        budget.Record(4.999);
        Assert.True(budget.Done);
    }

    [Fact]
    public void FiveEndsSearchEvenDuringFurtherAttempts()
    {
        var budget = new MergeAxisBudget();
        budget.Record(3.5);
        budget.Record(5);
        Assert.True(budget.Done);
    }

    [Fact]
    public void InteriorStepsAlternateAndStopBeforeBothParents()
    {
        Assert.Empty(Offsets(1000, null));
        Assert.Equal([700, 500, 800, 400, 900, 300, 1000, 200, 1100, 100], Offsets(1200, null));
    }

    [Fact]
    public void GapStepsExcludePreviouslyTriedCoordinates()
    {
        int[] offsets = Offsets(1200, 600);
        Assert.Equal(offsets.Length, offsets.Distinct().Count());
        Assert.Equal([1300, 1400, 1500, 1600], offsets.Skip(10));
    }

    [Fact]
    public void GapStopsAtLastWholeStepAndReversesOnlyWhenBlocked()
    {
        Assert.Equal([100, 200, 300], Offsets(0, 0, 350, -700));
        Assert.Equal([-100, -200], Offsets(0, 0, 50, -240));
        Assert.Empty(Offsets(0, 0, 50, -60));
        Assert.Equal(Enumerable.Range(1, 10).Select(i => 100 * i), Offsets(0, 0));
    }

    private static int[] Offsets(int separation, int? origin, params int[] walls)
    {
        DimLine left = Line(1, 0);
        DimLine right = Line(2, separation);
        var context = Context(new DimensionReferenceCounter(),
            [.. walls.Select(y => new PlanWallAxes.Axis(new XYZ(-10, Mm(y), 0), XYZ.BasisX, 100, 0))]);
        var search = new MergeAxisSearch(MergeFrame.Create(left, right), context, [], left, right, [])
        {
            Best = origin.HasValue ? Line(3, origin.Value) : null,
        };
        return [.. search.Additional(null).Select(trial => (int)UnitManager.FootToWholeMm(trial.Offset))];
    }
}

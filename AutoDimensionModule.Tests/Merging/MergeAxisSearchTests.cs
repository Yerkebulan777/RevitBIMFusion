using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Walls;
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
            budget.Record(MergeAxisBudget.SoftScore - 0.001);
        }

        budget.Record(MergeAxisBudget.SoftScore);
        budget.Record(null);
        budget.Record(0.5);
        Assert.False(budget.Done);
        budget.Record(MergeAxisBudget.StopScore - 0.001);
        Assert.True(budget.Done);
    }

    [Fact]
    public void StopScoreEndsSearchEvenDuringFurtherAttempts()
    {
        var budget = new MergeAxisBudget();
        budget.Record(0.4);
        budget.Record(MergeAxisBudget.StopScore);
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

    [Fact]
    public void DisjointWallLimitsSkipAllInteriorMeasurements()
    {
        DimLine left = Line(1, 0);
        DimLine right = Line(2, 2000);
        PlanWallAxes.Axis[] walls =
        [
            new(new XYZ(-10, Mm(-600), 0), XYZ.BasisX, 100, 0, 1),
            new(new XYZ(-10, Mm(2600), 0), XYZ.BasisX, 100, 0, 2),
        ];
        var context = Context(new DimensionReferenceCounter(), own: walls);
        var search = new MergeAxisSearch(MergeFrame.Create(left, right), context, [], left, right, []);
        Assert.Empty(search.Additional(null));
    }

    [Theory]
    [InlineData(4000, 2000, 1)]
    [InlineData(2000, 4000, -1)]
    [InlineData(2000, 2000, 1)]
    public void ShiftChoosesTheLargerGapEvenAboveTheTextThreshold(int forward, int backward, int normal)
    {
        DimLine left = Line(1, 0);
        DimLine right = Line(2, 0);
        var pair = MergeFrame.Create(left, right);
        PlanWallAxes.Axis[] walls =
        [
            new(new XYZ(-10, Mm(100 + forward), 0), XYZ.BasisX, 100, 0, 10),
            new(new XYZ(-10, Mm(100 - backward), 0), XYZ.BasisX, 100, 0, 11),
        ];
        var context = Context(new DimensionReferenceCounter(), walls);
        var (trial, _, trialMiss) = RoomMergePair.EvaluatePlanMergeAxis(pair, Mm(100), context, []);
        Assert.Null(trialMiss);
        Assert.Equal(1, trial.ShiftNormal.Y, 9);
        bool reverse = RoomMergePair.ShouldReverseWinner(RoomMergePair.BuildMergedLine(pair, trial), context);
        var (axis, _, rejection) = RoomMergePair.EvaluatePlanMergeAxis(pair, Mm(100), context, [], reverse: reverse);
        Assert.Null(rejection);
        Assert.Equal(normal, axis.ShiftNormal.Y, 9);
        Assert.Equal(100, UnitManager.FootToMm(axis.PerpOffset * axis.ShiftNormal.Y), 6);
    }

    [Fact]
    public void StageElevenMeasuresTheOppositeNormalOnlyAtTheWinningCoordinate()
    {
        using var limits = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        var measured = new List<(double Y, double Normal)>();
        var references = new DimensionReferenceCounter
        {
            Faces = line =>
            {
                if (line.OwnBoundaryElementIds.Count > 1)
                {
                    measured.Add((UnitManager.FootToWholeMm(line.PerpOffset * line.ShiftNormal.Y), line.ShiftNormal.Y));
                }

                return [];
            },
        };
        DimLine first = Line(1, 0);
        DimLine second = Line(2, 400) with { AlongMin = Mm(1000), AlongMax = Mm(2000) };
        DimLine winner = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], Context(references, UnequalGaps())));
        Assert.Equal(1, measured.First().Normal);
        Assert.Equal(-1, winner.ShiftNormal.Y);
        double y = UnitManager.FootToWholeMm(winner.PerpOffset * winner.ShiftNormal.Y);
        Assert.Contains((y, -1d), measured);
        Assert.All(measured.Where(m => m.Normal < 0), m => Assert.Equal(y, m.Y));
    }

    [Fact]
    public void StageTwelveReversesOnlyTheWinnerAndPreservesTheChain()
    {
        var context = SharedFaceMergerTests.CreateContext([]) with { Scoring = Context(new DimensionReferenceCounter(), UnequalGaps()) };
        DimLine a = SharedFaceMergerTests.Chain(context, 11, 0, 0, 1500, ["A", "B"]);
        DimLine b = SharedFaceMergerTests.Chain(context, 12, 100, 1500, 3500, ["B", "C"]);
        DimLine winner = Assert.Single(SharedFaceMergerTests.MergeLines(context, [a, b]).Rooms);
        Assert.Equal(-1, winner.ShiftNormal.Y);
        Assert.Equal(50, UnitManager.FootToWholeMm(winner.PerpOffset * winner.ShiftNormal.Y));
        Assert.Equal(["A", "B", "C"], winner.ReferenceKeys);
    }

    private static PlanWallAxes.Axis[] UnequalGaps() =>
    [
        new(new XYZ(-10, Mm(-8000), 0), XYZ.BasisX, 100, 0, 100),
        new(new XYZ(-10, Mm(3000), 0), XYZ.BasisX, 100, 0, 101),
    ];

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

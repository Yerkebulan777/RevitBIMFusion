using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Settings;
using AutoDimensionModule.Walls;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class FinalCollinearMergeTests
{
    [Theory]
    [InlineData(50, 300, 1, true)]
    [InlineData(560, 300, 1, true)]
    [InlineData(50, 301, 1, false)]
    [InlineData(50, 300, -1, false)]
    public void FinalJoinUsesCollinearGeometryAndSameNormal(double perp, double gap, int normal, bool accepted)
        => AssertFinalJoin(perp, gap, normal, accepted);

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void FinalJoinPerpLimitIsTheMergePairTolerance(double beyondLimitMm, bool accepted)
        => AssertFinalJoin(DimensionThresholds.MergeMaxPerpMm + beyondLimitMm, 300, 1, accepted);

    private static void AssertFinalJoin(double perp, double gap, int normal, bool accepted)
    {
        DimLine left = MergeAxisScoreTests.Line(1, 0, length: 2000);
        DimLine right = MergeAxisScoreTests.Line(2, perp * normal, normal, length: 2000) with
        {
            AlongMin = TestUnits.Mm(2000 + gap),
            AlongMax = TestUnits.Mm(4000 + gap),
        };
        MergeFrame frame = MergeFrame.Create(left, right);
        Assert.Equal(accepted, FinalCollinearMerge.BuildLine(left, right, frame.CreateSpanAtOffset(frame.Frame.PerpOffset), []) is not null);
    }

    [Fact]
    public void PerpendicularPartitionDoesNotBecomeAWallBetweenCollinearParents()
    {
        DimLine left = MergeAxisScoreTests.Line(1, 0, length: 2000);
        DimLine right = MergeAxisScoreTests.Line(2, 40, length: 2000);
        MergeFrame frame = MergeFrame.Create(left, right);
        PlanWallAxes.Axis parallel = new(new XYZ(0, TestUnits.Mm(20), 0), XYZ.BasisX, 10, 0, 100);
        PlanWallAxes.Axis partition = new(new XYZ(1, -10, 0), XYZ.BasisY, 20, 0, 101);
        RoomLineCornerJoin.AxisSpan axis = frame.CreateSpanAtOffset(frame.Frame.PerpOffset);
        Assert.NotNull(FinalCollinearMerge.BuildLine(left, right, axis, [partition]));
        Assert.Null(FinalCollinearMerge.BuildLine(left, right, axis, [parallel]));
    }

    [Fact]
    public void CombiningAggregateWithInteriorSupportCannotLoseItsRequiredMeasurement()
    {
        ChainFact aggregate = Fact(0, 0, 2000);
        ChainFact parts = Fact(1, 0, 1000, 2000);
        Assert.False(RetainedMerge.PreservesFinalMeasurements([aggregate, parts], parts));
        Assert.True(RetainedMerge.PreservesFinalMeasurements([Fact(0, 0, 1000), Fact(1, 1000, 2000)], parts));
    }

    [Fact]
    public void JoiningKeepsFrozenCornerAndCrossingMetadataFromBothParents()
    {
        DimLine left = MergeAxisScoreTests.Line(1, 0) with { CrossingFaceReferences = ["left"], CornerFaceReferences = ["corner-left"] };
        DimLine right = MergeAxisScoreTests.Line(2, 0) with { CrossingFaceReferences = ["right"], CornerFaceReferences = ["corner-right"] };
        MergeFrame frame = MergeFrame.Create(left, right);
        DimLine result = FinalCollinearMerge.BuildLine(left, right, frame.CreateSpanAtOffset(0), [])!;
        Assert.Equal(["left", "right"], result.CrossingFaceReferences);
        Assert.Equal(["corner-left", "corner-right"], result.CornerFaceReferences);
    }

    [Fact]
    public void OpeningDoesNotReplaceClearDistanceBetweenPartitions()
    {
        ChainFact partitions = Fact(341, 0, 120, 3720, 3840);
        ChainFact opening = Fact(362, -600, 1600, 2400, 5300);
        ChainFact joined = Fact(363, -600, 0, 120, 1600, 2400, 3720, 3840, 5300);

        Assert.False(RetainedMerge.PreservesFinalMeasurements([partitions, opening], joined, out var lost));
        Assert.Contains(new PlanMeasure(true, 121, 120, 3721, 3720), lost);
        Assert.DoesNotContain(new PlanMeasure(true, 1601, 1600, 2401, 2400), lost);
    }

    private static ChainFact Fact(int id, params double[] along)
        => new(id, false, 1, 0, 0, along.Select(value => new WitnessFact(value, 0, 0, (long)value + 1, WitnessHost.Crossing)).ToArray(), 5000);
}

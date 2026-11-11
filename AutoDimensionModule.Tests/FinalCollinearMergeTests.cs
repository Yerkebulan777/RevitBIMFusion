using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class FinalCollinearMergeTests
{
    [Theory]
    [InlineData(50, 300, 1, true)]
    [InlineData(51, 300, 1, false)]
    [InlineData(50, 301, 1, false)]
    [InlineData(50, 300, -1, false)]
    public void FinalJoinUsesCollinearGeometryAndSameNormal(double perp, double gap, int normal, bool accepted)
    {
        DimLine left = MergeAxisScoreTests.Line(1, 0, length: 2000);
        DimLine right = MergeAxisScoreTests.Line(2, perp * normal, normal, length: 2000) with
        {
            AlongMin = MergeAxisScoreTests.Mm(2000 + gap),
            AlongMax = MergeAxisScoreTests.Mm(4000 + gap),
        };
        MergeFrame frame = MergeFrame.Create(left, right);
        Assert.Equal(accepted, RoomLineMerger.BuildFinalCollinearLine(left, right, frame.CreateSpanAtOffset(frame.Frame.PerpOffset), []) is not null);
    }

    [Fact]
    public void NoShiftFrameDoesNotFlipTheShiftedParentSide()
    {
        DimLine frameLine = MergeAxisScoreTests.Line(1, 0, length: 3000) with { NoShift = true };
        DimLine shifted = MergeAxisScoreTests.Line(2, 0, -1, length: 2000) with
        {
            AlongMin = MergeAxisScoreTests.Mm(3100),
            AlongMax = MergeAxisScoreTests.Mm(5100),
        };
        MergeFrame frame = MergeFrame.Create(frameLine, shifted);
        DimLine joined = RoomLineMerger.BuildFinalCollinearLine(frameLine, shifted, frame.CreateSpanAtOffset(frame.Frame.PerpOffset), [])!;
        Assert.False(joined.NoShift);
        Assert.True(joined.ShiftNormal.Y < 0);
    }

    [Fact]
    public void PerpendicularPartitionDoesNotBecomeAWallBetweenCollinearParents()
    {
        DimLine left = MergeAxisScoreTests.Line(1, 0, length: 2000);
        DimLine right = MergeAxisScoreTests.Line(2, 40, length: 2000);
        MergeFrame frame = MergeFrame.Create(left, right);
        PlanWallAxes.Axis parallel = new(new XYZ(0, MergeAxisScoreTests.Mm(20), 0), XYZ.BasisX, 10, 0, 100);
        PlanWallAxes.Axis partition = new(new XYZ(1, -10, 0), XYZ.BasisY, 20, 0, 101);
        RoomLineCornerJoin.AxisSpan axis = frame.CreateSpanAtOffset(frame.Frame.PerpOffset);
        Assert.NotNull(RoomLineMerger.BuildFinalCollinearLine(left, right, axis, [partition]));
        Assert.Null(RoomLineMerger.BuildFinalCollinearLine(left, right, axis, [parallel]));
    }

    [Fact]
    public void CombiningAggregateWithInteriorSupportCannotLoseItsRequiredMeasurement()
    {
        ChainFact aggregate = Fact(0, 0, 2000);
        ChainFact parts = Fact(1, 0, 1000, 2000);
        Assert.False(RoomLineMerger.PreservesFinalMeasurements([aggregate, parts], parts));
        Assert.True(RoomLineMerger.PreservesFinalMeasurements([Fact(0, 0, 1000), Fact(1, 1000, 2000)], parts));
    }

    [Fact]
    public void JoiningKeepsFrozenCornerAndCrossingMetadataFromBothParents()
    {
        DimLine left = MergeAxisScoreTests.Line(1, 0) with { CrossingFaceReferences = ["left"], CornerFaceReferences = ["corner-left"] };
        DimLine right = MergeAxisScoreTests.Line(2, 0) with { CrossingFaceReferences = ["right"], CornerFaceReferences = ["corner-right"] };
        MergeFrame frame = MergeFrame.Create(left, right);
        DimLine result = RoomLineMerger.BuildFinalCollinearLine(left, right, frame.CreateSpanAtOffset(0), [])!;
        Assert.Equal(["left", "right"], result.CrossingFaceReferences);
        Assert.Equal(["corner-left", "corner-right"], result.CornerFaceReferences);
    }

    private static ChainFact Fact(int id, params double[] along)
        => new(id, false, 1, 0, 0, along.Select(value => new WitnessFact(value, 0, 0, (long)value + 1, WitnessHost.Crossing)).ToArray(), [], 5000, string.Empty, 0);
}

using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Selection;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class CornerReferenceProtectionTests
{
    [Fact]
    public void PartitionCrossingTheDimensionDoesNotInheritCornerPriorityFromHost()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 15, 0, [])
        {
            Adopted = new Dictionary<long, string> { [101] = "corner", [102] = "corner" },
        };
        DimensionReferenceSelection.Input input = new(line, [101, 102],
            [new("outer", 101, new(100, 1000, 0, 101), true) { Host = WitnessHost.Crossing },
             new("inner", 101, new(100, 1000, 120, 101), true) { Host = WitnessHost.Crossing },
             new("right", 102, new(100, 1000, 3720, 102), false) { Host = WitnessHost.Crossing }]);

        var decision = DimensionReferenceSelection.PrepareReferenceDecisions([input])[0];

        Assert.Equal(["outer", "inner"], decision.CrossingFaces);
        Assert.Equal(["right"], decision.CornerFaces);
    }

    [Theory]
    [InlineData("corner", true, 5215024L)]
    [InlineData("corner", true, 9000000L)]
    [InlineData("reach", false, 5215024L)]
    [InlineData("probe", false, 5215024L)]
    public void SharedFacesReachLedgerWithoutEarlyCrossingExclusion(string reason, bool corner, long hostId)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 1,
            Score = new DimLineScore(0, 0, 1000),
            Adopted = new Dictionary<long, string> { [5215024] = reason },
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [5215024, 2],
                [new("shared", 5215024, new(100, 1000, 0, hostId), false),
                 new("own", 2, new(100, 1000, 1300, 2), false)]),
            new(line with { TraceId = 2, Adopted = new Dictionary<long, string>() }, [5215024, 3],
                [new("shared", 5215024, new(100, 1000, 0, 5215024), true),
                 new("cross", 3, new(100, 1000, 3000, 3), false)]),
        ];

        var decisions = DimensionReferenceSelection.EvaluateLineCandidates(inputs);

        Assert.Contains(0, decisions[0].References.Selected.Faces);
        Assert.DoesNotContain("shared", decisions[0].References.ExcludedFaces);
        Assert.Null(decisions[0].References.Dropped[0]);
        Assert.Empty(decisions[0].References.CrossingFaces);
        Assert.Equal(corner, decisions[0].References.CornerFaces.Contains("shared"));
        Assert.Contains(0, decisions[1].References.Selected.Faces);
        Assert.All(decisions, decision => Assert.Null(decision.Removal));
    }
}

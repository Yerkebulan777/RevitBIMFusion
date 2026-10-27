using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class CornerReferenceProtectionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CornerBonusIsComparedWithCrossingAndInteriorBonuses(bool crossing, bool corner)
    {
        var donor = new ChainFact(0, false, 1, 0, -500,
            [new(1000, -100, 100, 5215024, WitnessHost.Along) { IsCorner = corner },
             new(2000, -100, 100, 2, WitnessHost.Along)], [], 3000, string.Empty, 0, Score: new DimLineScore(0.5, 0.5, 0.5, 1000));
        var other = new ChainFact(1, false, 1, 0, 500,
            [new(0, -100, 100, 3, WitnessHost.Along),
             new(1000, -100, 100, 5215024, WitnessHost.Along) { CrossesLine = crossing },
             new(3000, -100, 100, 4, WitnessHost.Along)], [], 3000, string.Empty, 0, Score: new DimLineScore(0.5, 0.5, 0.5, 1000));
        var placement = new ReferenceLedger.Placement([donor, other]);

        placement.ConfirmAcceptedReferences(1, [true, true, true]);

        Assert.Equal(corner && !crossing, placement.GetRetainedReferences(0)[0]);
        Assert.True(placement.GetRetainedReferences(0)[1]);
        Assert.True(placement.GetRetainedReferences(1)[1]);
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
            Score = new DimLineScore(0, 0, 0, 1000),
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

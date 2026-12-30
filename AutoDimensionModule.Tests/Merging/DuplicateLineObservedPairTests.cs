using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Selection;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DuplicateLineObservedPairTests
{
    [Fact]
    public void OneGeometricDuplicateRemovesTheLowerScoredObservedLine()
    {
        // TEST_AR1_M3, view 3506938, DimStep.SmallRoom; line coordinates are rounded to the nearest mm in the journal.
        var firstLine = new DimLine(XYZ.BasisY, XYZ.BasisX.Negate(), TestUnits.Mm(7125), TestUnits.Mm(10725), TestUnits.Mm(-6125), []) { Weight = BoundaryWeight.Brickwork };
        var secondLine = new DimLine(XYZ.BasisY, XYZ.BasisX, TestUnits.Mm(7347), TestUnits.Mm(10925), TestUnits.Mm(7392), []) { Weight = BoundaryWeight.Brickwork };
        var first = new DuplicateLineFilter.Candidate([5188443, 5205223, 5638313], ["5188443:6", "5188443:5", "5638313:5"], 3.64, 65, firstLine)
        {
            FaceAlongMm = [0, 200, 3600],
            FaceHostIds = [5188443, 5188443, 5638313],
        };
        var second = new DuplicateLineFilter.Candidate([5188443, 5205223], ["5205223:18"], 3.01, 411, secondLine)
        {
            FaceAlongMm = [3378],
            FaceHostIds = [5205223],
        };

        var decisions = DuplicateLineFilter.SelectSurvivingLines([first, second]);

        Assert.Contains(1, decisions[0].Partners);
        Assert.Contains(0, decisions[1].Partners);
        Assert.Null(decisions[0].Removal);
        Assert.True(Assert.IsType<DuplicateLineFilter.Removal>(decisions[1].Removal).Similar);
    }

}

using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;
using static AutoDimensionModule.Tests.SharedFaceMergerTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class DimensionPlanTests
{
    [Fact]
    public void RejectedFinalMergeKeepsTheSelectedAxesAndForecastAfterGridRemoval()
    {
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = CreateContext([]);
        DimLine left = Chain(context, 11, 250, 0, 700, ["A", "B"]) with
        {
            AlongMax = Mm(1430),
            ReferenceKeys = ["A", "B", "Grid", "C"],
        };
        DimLine right = Chain(context, 12, 0, 1430, 3430, ["C", "D"]);
        const int gridId = 101;
        context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId(gridId)), [new XYZ(Mm(730), 0, 0)], gridId, WitnessHost.Grid)
        {
            StableKey = "Grid",
            Weight = BoundaryWeight.Auxiliary,
        });

        DimensionPlan.Result result = DimensionPlan.OptimizeLinePositions(context, RunLines.FromLines([left, right]), []);

        Assert.Contains(DimLineJournal.Lines, row => row.Contains("Final collinear: view reject"));
        Assert.Equal(2, result.Lines.Rooms.Count);
        DimLine selectedLeft = Assert.Single(result.Lines.Rooms, line => line.TraceId == left.TraceId);
        DimLine selectedRight = Assert.Single(result.Lines.Rooms, line => line.TraceId == right.TraceId);
        Assert.Equal(Mm(250), selectedLeft.PerpOffset, precision: 9);
        Assert.Equal(0, selectedRight.PerpOffset, precision: 9);
        Assert.Equal(["A", "B", "C"], selectedLeft.ReferenceKeys);

        HashSet<PlanMeasure> required = PlanCoverage.CollectMeasuredPairs(result.Verification.R0Chains);
        Assert.DoesNotContain(required, measure => measure.HostA == gridId || measure.HostB == gridId);
        Assert.Contains(new PlanMeasure(true, 'B', 700, 'C', 1430), required);

        LabelLayoutReuse.Forecast text = Assert.IsType<LabelLayoutReuse.Forecast>(result.TextLayout);
        Assert.Equal(2, text.Chains.Length);
        ChainFact predictedLeft = Assert.Single(text.Chains, chain => chain.TraceId == selectedLeft.TraceId);
        ChainFact predictedRight = Assert.Single(text.Chains, chain => chain.TraceId == selectedRight.TraceId);
        Assert.Equal(250, predictedLeft.PerpMm, precision: 9);
        Assert.Equal(0, predictedRight.PerpMm, precision: 9);
        Assert.Empty(PlanCoverage.FindLostMeasures(required, PlanCoverage.CollectMeasuredPairs(text.Chains)));
        Assert.Equal(text.Labels.Length, result.Verification.Labels);
    }
}

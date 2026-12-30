using Autodesk.Revit.DB;
using AutoDimensionModule.Dimensions;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Pipeline;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Selection;
using AutoDimensionModule.TextLayout;
using AutoDimensionModule.Walls;
using Xunit;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;
using static AutoDimensionModule.Tests.TestUnits;
using static AutoDimensionModule.Tests.SharedFaceMergerTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class DimensionPlanTests
{
    [Fact]
    public void PlacementDoesNotReapplyMergeDistanceLimit()
    {
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = CreateContext([new(new XYZ(0, Mm(-1250), 0), XYZ.BasisX, Mm(2000), 0, 55)]);
        DimLine line = Chain(context, 11, 50, 0, 2000, ["A", "B"]).WithAdopted([new ElementId(55)], "dup");

        DimensionPlan.OptimizeLinePositions(context, RunLines.FromLines([line]), []);

        Assert.DoesNotContain(DimLineJournal.Lines, row => row.Contains("wall-axis"));
    }

    [Fact]
    public void PlacementRechecksAdjacentFacesFromOpposingParents()
    {
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = CreateContext([
            new(new XYZ(Mm(400), Mm(-300), 0), XYZ.BasisY, Mm(400), Mm(50), 11),
            new(new XYZ(Mm(600), Mm(400), 0), XYZ.BasisY, Mm(600), Mm(50), 12),
        ]);
        DimLine source = Chain(context, 11, 50, 0, 2000, ["A", "B"]);
        MergeFrame pair = MergeFrame.Create(source, Line(12, 0, sign: -1));
        DimLine merged = RoomMergePair.BuildMergedLine(pair, pair.CreateSpanAtOffset(Mm(50))) with
        {
            TraceId = source.TraceId, ReferenceKeys = source.ReferenceKeys, Score = source.Score,
        };

        DimensionPlan.OptimizeLinePositions(context, RunLines.FromLines([merged]), []);

        Assert.Contains(DimLineJournal.Lines, row => row.Contains("side-segment 11/12 100<500"));
    }

    [Fact]
    public void FinalMergeKeepsTheMergedLineAndForecastAfterGridRemoval()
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

        Assert.DoesNotContain(DimLineJournal.Lines, row => row.Contains("Final collinear: view reject"));
        DimLine merged = Assert.Single(result.Lines.Rooms);
        Assert.Contains("A", merged.ReferenceKeys);
        Assert.Contains("D", merged.ReferenceKeys);
        Assert.DoesNotContain("Grid", merged.ReferenceKeys);

        HashSet<PlanMeasure> required = PlanCoverage.CollectMeasuredPairs(result.Verification.R0Chains);
        Assert.DoesNotContain(required, measure => measure.HostA == gridId || measure.HostB == gridId);
        Assert.Contains(new PlanMeasure(true, 'B', 700, 'C', 1430), required);

        LabelLayoutReuse.Forecast text = Assert.IsType<LabelLayoutReuse.Forecast>(result.TextLayout);
        ChainFact predicted = Assert.Single(text.Chains, chain => chain.TraceId == merged.TraceId);
        Assert.Equal(merged.TraceId, predicted.TraceId);
        Assert.Empty(PlanCoverage.FindLostMeasures(required, PlanCoverage.CollectMeasuredPairs(text.Chains)));
        Assert.Equal(text.Labels.Length, result.Verification.Labels);
    }

    [Fact]
    public void FlippedTargetNormalComparesObstaclesAgainstOriginalTextSide()
    {
        DimLineJournal.Lines.Clear();
        // Obstacles on -Y of p0=0 (non-text side) and on -Y of shifted +750mm (where target normal flips to -Y because of wall at y=1150mm).
        var obstacles = new LabelObstacles(
        [
            new LabelObstacle(LabelQuad.FromBox(new XyBox(Mm(200), Mm(-200), Mm(800), Mm(-50))), "non-text-side"),
            new LabelObstacle(LabelQuad.FromBox(new XyBox(Mm(200), Mm(650), Mm(800), Mm(730))), "shifted-flipped"),
        ]);
        var wall = new PlanWallAxes.Axis(new XYZ(0, Mm(1150), 0), XYZ.BasisX, Mm(2000), 0);
        DimLineContext scoring = Context(new DimensionReferenceCounter(), walls: [wall]);
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        var context = new DimensionRunContext(new DimensionTextLayoutSession(obstacles), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());
        context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId('A')), [new XYZ(Mm(0), Mm(-200), 0), new XYZ(Mm(0), Mm(1000), 0)], 'A', WitnessHost.Crossing)
        {
            StableKey = "A",
            Weight = BoundaryWeight.Brickwork,
        });
        context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId('B')), [new XYZ(Mm(1000), Mm(-200), 0), new XYZ(Mm(1000), Mm(1000), 0)], 'B', WitnessHost.Crossing)
        {
            StableKey = "B",
            Weight = BoundaryWeight.Brickwork,
        });
        DimLine line = Line(11, 0) with
        {
            TraceId = context.Scoring.TraceIds.Allocate(),
            AlongMin = Mm(0),
            AlongMax = Mm(1000),
            ReferenceKeys = ["A", "B"],
            ReferenceAlongFt = [Mm(0), Mm(1000)],
            ReferenceOwners = [new FaceDuplicates.Owner('A', BoundaryWeight.Brickwork), new FaceDuplicates.Owner('B', BoundaryWeight.Brickwork)],
            ReferenceFaces = [new FaceKey('A', Mm(0), 0, 0), new FaceKey('B', Mm(1000), 0, 0)],
            Score = new DimLineScore(-1, -1, 50),
        };

        DimensionPlan.OptimizeLinePositions(context, RunLines.FromLines([line]), []);

        Assert.Contains(DimLineJournal.Lines, row => row.Contains($"#{line.TraceId} plan axis +750 mm: body - obstacles 1 > 0"));
    }

    [Fact]
    public void FineNeighborShiftResolvesBlockedFitOnNegativeSideWhenPositiveSideIsBlocked()
    {
        DimLineJournal.Lines.Clear();
        DimLineContext scoring = Context(new DimensionReferenceCounter());
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        var context = new DimensionRunContext(new DimensionTextLayoutSession(), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());

        context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId('A')), [new XYZ(Mm(0), Mm(-500), 0), new XYZ(Mm(0), Mm(500), 0)], 'A', WitnessHost.Crossing) { StableKey = "A", Weight = BoundaryWeight.Brickwork });
        context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId('B')), [new XYZ(Mm(1000), Mm(-500), 0), new XYZ(Mm(1000), Mm(500), 0)], 'B', WitnessHost.Crossing) { StableKey = "B", Weight = BoundaryWeight.Brickwork });
        context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId('C')), [new XYZ(Mm(0), Mm(-500), 0), new XYZ(Mm(0), Mm(500), 0)], 'C', WitnessHost.Crossing) { StableKey = "C", Weight = BoundaryWeight.Brickwork });
        context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId('D')), [new XYZ(Mm(3000), Mm(-500), 0), new XYZ(Mm(3000), Mm(500), 0)], 'D', WitnessHost.Crossing) { StableKey = "D", Weight = BoundaryWeight.Brickwork });

        DimLine blocked = Line(11, 0, sign: 1, length: 1000) with
        {
            TraceId = context.Scoring.TraceIds.Allocate(),
            AlongMin = Mm(0),
            AlongMax = Mm(1000),
            ReferenceKeys = ["A", "B"],
            ReferenceAlongFt = [Mm(0), Mm(1000)],
            ReferenceOwners = [new FaceDuplicates.Owner('A', BoundaryWeight.Brickwork), new FaceDuplicates.Owner('B', BoundaryWeight.Brickwork)],
            ReferenceFaces = [new FaceKey('A', Mm(0), 0, 0), new FaceKey('B', Mm(1000), 0, 0)],
            Score = new DimLineScore(1, 0, 1000),
        };
        DimLine blocker = Line(12, -80, sign: -1, length: 3000) with
        {
            TraceId = context.Scoring.TraceIds.Allocate(),
            AlongMin = Mm(0),
            AlongMax = Mm(3000),
            ReferenceKeys = ["C", "D"],
            ReferenceAlongFt = [Mm(0), Mm(3000)],
            ReferenceOwners = [new FaceDuplicates.Owner('C', BoundaryWeight.Brickwork), new FaceDuplicates.Owner('D', BoundaryWeight.Brickwork)],
            ReferenceFaces = [new FaceKey('C', Mm(0), 0, 0), new FaceKey('D', Mm(3000), 0, 0)],
            Score = new DimLineScore(0, 0, 1000),
        };

        DimensionPlan.Result result = DimensionPlan.OptimizeLinePositions(context, RunLines.FromLines([blocked, blocker]), []);

        Assert.Contains(DimLineJournal.Lines, row => row.Contains($"#{blocker.TraceId} plan neighbor fit shift: -"));
        Assert.Equal(0, result.Verification.Key.U);
        Assert.Equal(0, result.Verification.Key.C);
    }
}

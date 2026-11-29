using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class RetainedLineScoreTests
{
    [Fact]
    public void CompletingRetainedMeasurementDoesNotRecollectDeletedReferences()
    {
        var counter = new DimensionReferenceCounter
        {
            Faces = _ => throw new InvalidOperationException("Deleted references must not be recollected."),
            PackingResult = line => MergeAxisScoreTests.F(line, line.ReferenceAlongFt.Count == 2 ? 1 : -1),
        };
        DimLineContext context = MergeAxisScoreTests.Context(counter);
        DimLine source = MergeAxisScoreTests.Line(1, 0) with { OwnBoundaryElementIds = [new ElementId(1), new ElementId(2)] };
        DimLine measured = source.WithScore([0, 1000], collisionCount: 3) with
        {
            ReferenceAlongFt = [0, MergeAxisScoreTests.Mm(1000)],
            ReferenceFaces = [new FaceKey(2, 0, 0, 0), new FaceKey(2, 1, 0, 0)],
        };
        DimLine completed = context.CompleteMeasuredScore(measured);
        Assert.Equal(2, completed.ReferenceAlongFt.Count);
        Assert.Equal(3, completed.Score!.Value.CollisionCount);
        Assert.Equal(measured.Score!.Value.StepDensity, completed.Score.Value.StepDensity);
    }

    [Fact]
    public void RemovedHostCannotRemainAnOwnWallInCompletedScore()
    {
        PlanWallAxes.Axis wall = new(new XYZ(0, 1, 0), XYZ.BasisX, 10, 0, 1);
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [wall], [], new TraceIds());
        DimLine retained = MergeAxisScoreTests.Line(1, 0) with
        {
            OwnBoundaryElementIds = [new ElementId(2)],
            OwnWall = 1,
        };
        DimLine completed = context.CompleteMeasuredScore(retained.WithScore([0, 1000], 0));
        Assert.Null(completed.OwnWall);
        Assert.Null(completed.Score!.Value.OwnWall);
    }

    [Fact]
    public void ImmutableCompletedFactorsCanBeReusedWhileNeighboursAreRescored()
    {
        var counter = new DimensionReferenceCounter { PackingResult = line => MergeAxisScoreTests.F(line, 1) };
        DimLineContext context = MergeAxisScoreTests.Context(counter);
        DimLine source = MergeAxisScoreTests.Line(1, 0, length: 2000).WithScore([0, 2000], 3) with { ReferenceAlongFt = [0, MergeAxisScoreTests.Mm(2000)] };
        DimLine completed = context.CompleteMeasuredScore(source);
        DimLine obstacle = new(XYZ.BasisY, XYZ.BasisX.Negate(), MergeAxisScoreTests.Mm(-300), MergeAxisScoreTests.Mm(2000), MergeAxisScoreTests.Mm(-1000), []) { TraceId = 2 };
        DimLine crowded = DimLineCrowding.RecalculateCrowdingAndCrossings(completed, [obstacle], []);
        DimLine freed = DimLineCrowding.RecalculateCrowdingAndCrossings(completed, [], []);
        Assert.True(crowded.Score!.Value.Crowding < freed.Score!.Value.Crowding);
        Assert.Equal(completed.Score!.Value.CollisionCount, freed.Score.Value.CollisionCount);
        Assert.Equal(0, freed.Score.Value.LineCrossings);
    }
}

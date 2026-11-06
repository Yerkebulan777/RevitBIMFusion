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
        Assert.Equal(1, completed.Score!.Value.TextMargin);
        Assert.Equal(3, completed.Score.Value.CollisionCount);
        Assert.Equal(measured.Score!.Value.Density, completed.Score.Value.Density);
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
        Assert.Equal(completed.Score.Value.TextMargin, freed.Score.Value.TextMargin);
        Assert.Equal(0, freed.Score.Value.LineCrossings);
    }

    [Fact]
    public void SegmentSelectionReturnsCachedSourcesWithFinalNeighbourScores()
    {
        ChainFact[] facts = [Fact(0, 0, [0, 1000, 2000, 3000]), Fact(1, 500, [1000, 2000])];
        var cache = new RetainedLineScoreCache();
        ReferenceLedger.SegmentPlan plan = ReferenceLedger.BuildSegments(facts, pieces =>
        {
            DimLine[] sources = [.. pieces.Select(Prepare)];
            DimLine[] neighbours = [.. sources];
            for (int i = 0; i < sources.Length; i++)
            {
                ReferenceLedger.LedgerPiece piece = pieces[i];
                DimLine source = sources[i];
                sources[i] = cache.Score(piece.Chain, piece.References, () => Measure(source),
                    measured => DimLineCrowding.RecalculateCrowdingAndCrossings(measured, neighbours, []));
            }
            return sources;
        });

        Assert.Equal(0, plan.RemovedSegments);
        Assert.Equal([0, 1], plan.Pieces.Select(static piece => piece.Chain));
        Assert.True(cache.Full >= 2);
        Assert.True(cache.Reused > 0);
        DimLine[] finalNeighbours = [.. plan.Pieces.Select(Prepare)];
        foreach (ReferenceLedger.LedgerPiece piece in plan.Pieces)
        {
            DimLine expected = DimLineCrowding.RecalculateCrowdingAndCrossings(Measure(Prepare(piece)), finalNeighbours, []);
            DimLine actual = Assert.IsType<DimLine>(piece.Source);
            Assert.Equal(expected.Score, actual.Score);
            Assert.Equal(expected.ReferenceAlongFt, actual.ReferenceAlongFt);
            Assert.Equal(expected.ReferenceFaces, actual.ReferenceFaces);
        }

        static ChainFact Fact(int chain, double perp, double[] positions) => new(chain, false, 1, 0, perp,
            [.. positions.Select(position => new WitnessFact(position, -100, 100, (long)position, WitnessHost.Along))], [], 3000, string.Empty, 0);

        DimLine Prepare(ReferenceLedger.LedgerPiece piece)
        {
            double[] positions = [.. piece.References.Select(index => facts[piece.Chain].Witnesses[index].AlongMm)];
            return MergeAxisScoreTests.Line(piece.Chain + 1, facts[piece.Chain].PerpMm) with
            {
                AlongMin = MergeAxisScoreTests.Mm(positions[0]),
                AlongMax = MergeAxisScoreTests.Mm(positions[^1]),
                ReferenceAlongFt = [.. positions.Select(MergeAxisScoreTests.Mm)],
                ReferenceFaces = [.. piece.References.Select(index => new FaceKey(piece.Chain + 1, index, 0, 0))],
            };
        }

        static DimLine Measure(DimLine source)
        {
            double[] positions = [.. source.ReferenceAlongFt.Select(static along => along * 304.8)];
            DimLine measured = source.WithScore(positions, collisionCount: 0);
            return measured with { Score = measured.Score!.Value with { MeanDensity = source.TraceId == 2 ? 1 : 0 } };
        }
    }

    [Fact]
    public void CacheMatchesFullMeasurementThroughDeletionsSplitsAndNeighbourChanges()
    {
        var cache = new RetainedLineScoreCache();
        var counter = new DimensionReferenceCounter { PackingResult = line => MergeAxisScoreTests.F(line, line.ReferenceAlongFt.Count == 2 ? 1 : -1) };
        DimLineContext context = MergeAxisScoreTests.Context(counter);
        DimLine neighbour = new(XYZ.BasisY, XYZ.BasisX.Negate(), MergeAxisScoreTests.Mm(-300), MergeAxisScoreTests.Mm(2000), MergeAxisScoreTests.Mm(-1000), []) { TraceId = 2 };
        int[][] states = [[0, 1, 2, 3], [0, 1], [2, 3], [0, 1], [0, 1, 2, 3]];
        for (int state = 0; state < states.Length; state++)
        {
            int[] references = states[state];
            DimLine[] neighbours = state % 2 == 0 ? [neighbour] : [];
            DimLine actual = cache.Score(0, references, Measure, Complete);
            DimLine expected = Complete(Measure());
            Assert.Equal(expected.Score, actual.Score);
            Assert.Equal(expected.ReferenceAlongFt, actual.ReferenceAlongFt);
            Assert.Equal(expected.ReferenceFaces, actual.ReferenceFaces);

            DimLine Measure()
            {
                double[] alongMm = [.. references.Select(static value => value * 1000d)];
                DimLine source = MergeAxisScoreTests.Line(1, 0, length: 4000).WithScore(alongMm, collisionCount: references.Length) with
                {
                    ReferenceAlongFt = [.. alongMm.Select(MergeAxisScoreTests.Mm)],
                    ReferenceFaces = [.. references.Select(static value => new FaceKey(value + 1, value, 0, 0))],
                };
                return context.CompleteMeasuredScore(source);
            }
            DimLine Complete(DimLine measured) => DimLineCrowding.RecalculateCrowdingAndCrossings(measured, neighbours, []);
        }
        Assert.Equal(3, cache.Full);
        Assert.Equal(2, cache.Reused);
    }

    [Fact]
    public void GetOrMeasureAndCompleteCrowdingReuseWallFactorsAcrossNeighbourUpdates()
    {
        var cache = new RetainedLineScoreCache();
        var counter = new DimensionReferenceCounter { PackingResult = line => MergeAxisScoreTests.F(line, 1) };
        PlanWallAxes.Axis nearWall = new(new XYZ(0, MergeAxisScoreTests.Mm(600), 0), XYZ.BasisX, MergeAxisScoreTests.Mm(4000), 0, 99);
        PlanWallAxes.Axis farWall = new(new XYZ(0, MergeAxisScoreTests.Mm(50000), 0), XYZ.BasisX, MergeAxisScoreTests.Mm(4000), 0, 98);
        PlanWallAxes.Axis ownWall = new(new XYZ(0, MergeAxisScoreTests.Mm(400), 0), XYZ.BasisX, MergeAxisScoreTests.Mm(4000), 0, 1);
        PlanWallAxes.Axis[] walls = [nearWall, farWall, ownWall];
        DimLineContext context = MergeAxisScoreTests.Context(counter, walls);
        DimLine neighbour = new(XYZ.BasisY, XYZ.BasisX.Negate(), MergeAxisScoreTests.Mm(-300), MergeAxisScoreTests.Mm(2000), MergeAxisScoreTests.Mm(-1000), []) { TraceId = 2 };
        int factoryCalls = 0;
        int[][] states = [[0, 1, 2], [0, 1], [0, 1, 2], [0, 1]];
        for (int state = 0; state < states.Length; state++)
        {
            int[] references = states[state];
            DimLine[] neighbours = state % 2 == 0 ? [neighbour] : [];
            DimLine? measured = cache.GetOrMeasure(0, references, () =>
            {
                factoryCalls++;
                return BuildCompleted(references);
            });
            Assert.NotNull(measured);
            DimLine actual = cache.CompleteCrowding(0, references, measured!, neighbours, walls);
            DimLine expected = DimLineCrowding.RecalculateCrowdingAndCrossings(BuildCompleted(references), neighbours, walls);
            Assert.Equal(expected.Score, actual.Score);
        }

        Assert.Equal(2, factoryCalls);
        Assert.Equal(2, cache.Full);
        Assert.Equal(2, cache.Reused);

        DimLine BuildCompleted(int[] references)
        {
            double[] alongMm = [.. references.Select(static value => value * 1000d)];
            DimLine source = MergeAxisScoreTests.Line(1, 0, length: 2000).WithScore(alongMm, collisionCount: 0) with
            {
                OwnBoundaryElementIds = [new ElementId(1)],
                ReferenceAlongFt = [.. alongMm.Select(MergeAxisScoreTests.Mm)],
                ReferenceFaces = [.. references.Select(static value => new FaceKey(value + 1, value, 0, 0))],
            };
            return context.CompleteMeasuredScore(source);
        }
    }
}

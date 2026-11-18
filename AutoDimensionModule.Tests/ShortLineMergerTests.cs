using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class ShortLineMergerTests
{
    [Theory]
    [InlineData(3300, false)]
    [InlineData(2400, true)]
    public void RejectsNewDuplicateButAllowsExistingDuplicate(double neighbourOffset, bool merges)
    {
        var wall = new PlanWallAxes.Axis(new XYZ(0, Mm(1700), 0), XYZ.BasisX, Mm(3000), HalfWidth: 0, HostId: 12);
        DimensionRunContext context = CreateContext([wall]);
        DimLine first = Chain(context, 11, 0, 0, 600, ["A", "B"]);
        DimLine second = Chain(context, 12, 1000, 600, 2000, ["B", "C"]);
        DimLine neighbour = Chain(context, 13, neighbourOffset, 0, 600, ["A", "B"]) with { AlongMax = Mm(1100) };

        RunLines result = ShortLineMerger.Merge(context, new RunLines([first, second, neighbour], []));

        Assert.Equal(merges ? 2 : 3, result.Rooms.Count);
        Assert.Contains(result.Rooms, line => line.TraceId == neighbour.TraceId);
        if (merges)
        {
            Assert.Contains(result.Rooms, line => line.ReferenceKeys.SequenceEqual(["A", "B", "C"]));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TriesNextSharedFacePairAfterRejectingTheNearestByItsAverage(bool rejectNearest)
    {
        DimensionRunContext context = CreateContext([]);
        DimLine source = Chain(context, 11, 0, 0, 600, ["A", "B"]);
        DimLine unrelated = Chain(context, 12, 50, 0, 1500, ["X", "Y"]);
        DimLine near = Chain(context, 13, 100, 600, 2000, ["B", "C"]) with
        {
            Score = rejectNearest ? new DimLineScore(12, 12, 500) : new DimLineScore(-1, -1, 50),
        };
        DimLine far = Chain(context, 14, 750, -1400, 0, ["D", "A"]);

        RunLines result = ShortLineMerger.Merge(context, new RunLines([source, unrelated, near, far], []));

        DimLine joined = Assert.Single(result.Rooms, line => line.ReferenceKeys.Count == 3);
        Assert.Equal(rejectNearest ? ["D", "A", "B"] : ["A", "B", "C"], joined.ReferenceKeys);
        Assert.Contains(result.Rooms, line => line.TraceId == (rejectNearest ? near.TraceId : far.TraceId));
        Assert.Contains(result.Rooms, line => line.TraceId == unrelated.TraceId);
        Assert.Empty(PlanCoverage.FindLostMeasures(Measures(context, [source, unrelated, near, far]), Measures(context, result.Rooms)));
    }

    private static DimensionRunContext CreateContext(IReadOnlyList<PlanWallAxes.Axis> own)
    {
        DimLineContext scoring = Context(new DimensionReferenceCounter(), own: own);
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        return new DimensionRunContext(new DimensionTextLayoutSession(), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());
    }

    private static DimLine Chain(DimensionRunContext context, int wall, double offset, double start, double end, string[] keys)
    {
        double[] along = [start, end];
        for (int i = 0; i < keys.Length; i++)
        {
            int host = keys[i][0];
            context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId(host)), [new XYZ(Mm(along[i]), 0, 0)], host, WitnessHost.Crossing)
            {
                StableKey = keys[i],
                Weight = BoundaryWeight.Brickwork,
            });
        }

        return Line(wall, offset) with
        {
            TraceId = context.Scoring.TraceIds.Allocate(),
            AlongMin = Mm(start),
            AlongMax = Mm(end),
            ReferenceKeys = keys,
            ReferenceAlongFt = [.. along.Select(Mm)],
            ReferenceOwners = [.. keys.Select(static key => new FaceDuplicates.Owner(key[0], BoundaryWeight.Brickwork))],
            ReferenceFaces = [.. keys.Select((key, index) => new FaceKey(key[0], Mm(along[index]), 0, 0))],
            Score = new DimLineScore(-1, -1, 50),
        };
    }

    private static HashSet<PlanMeasure> Measures(DimensionRunContext context, IEnumerable<DimLine> lines)
        => PlanCoverage.CollectMeasuredPairs(lines.Select(line => DimensionChainRequests.CreateRetainedChainFact(context, line, context.ReferencesOf(line))!));
}

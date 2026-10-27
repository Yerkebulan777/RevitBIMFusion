using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class SharedSupportsScoreTests
{
    [Theory]
    [InlineData(0, 2, 0)]
    [InlineData(1, 2, 0.5)]
    [InlineData(1, 3, 0.6666666666666666)]
    [InlineData(1, 5, 0.8)]
    [InlineData(2, 2, 0.6666666666666666)]
    [InlineData(2, 5, 0.8888888888888888)]
    public void BonusGrowsWithSharedElementsAndTheirLiveLineCounts(int shared, int lineCount, double expected)
    {
        var usage = new SupportUsage();
        long[] hosts = [.. Enumerable.Range(1, shared).Select(static id => (long)id)];
        DimLine[] lines = [.. Enumerable.Range(1, lineCount).Select(id => Line(id, XYZ.BasisX, hosts))];
        foreach (DimLine line in lines)
        {
            usage.Add(line);
        }

        Assert.Equal(expected, usage.MeasureSharedSupports(lines[0], lines[1]).Value, 12);
        Assert.Equal(expected, usage.MeasureSharedSupports(lines[1], lines[0]).Value, 12);
    }

    [Fact]
    public void DifferentFacesOfOneElementCountAsOneSupportPerLine()
    {
        var usage = new SupportUsage();
        DimLine left = Line(1, XYZ.BasisX, 10, 10, 10);
        DimLine right = Line(2, XYZ.BasisX, 10, 10);
        usage.Add(left);
        usage.Add(right);

        var score = usage.MeasureSharedSupports(left, right);

        Assert.Equal(0.5, score.Value);
        Assert.Equal("supports=[10:2] evidence=1", score.Details);
        Assert.Equal(0, DimPairScore.SharedFacesShare(left.ReferenceFaces, right.ReferenceFaces));
    }

    [Fact]
    public void UnconfirmedElementIdsDoNotGiveSupportBonus()
    {
        var usage = new SupportUsage();
        DimLine left = Line(1, XYZ.BasisX) with { DimensionElementIds = [10], Adopted = new Dictionary<long, string> { [10] = "reach" } };
        DimLine right = Line(2, XYZ.BasisX) with { DimensionElementIds = [10] };
        usage.Add(left);
        usage.Add(right);

        Assert.Equal(0, usage.MeasureSharedSupports(left, right).Value);
        Assert.Equal("supports=[] evidence=0", usage.MeasureSharedSupports(left, right).Details);
    }

    [Fact]
    public void CountsOnlyLinesParallelToBothParentsIncludingReversedDirections()
    {
        var usage = new SupportUsage();
        DimLine left = Line(1, XYZ.BasisX, 10), right = Line(2, XYZ.BasisX.Negate(), 10);
        usage.Add(left);
        usage.Add(right);
        usage.Add(Line(3, XYZ.BasisY, 10));
        usage.Add(Line(4, new XYZ(1, 1, 0).Normalize(), 10));
        usage.Add(Line(5, XYZ.BasisX.Negate(), 10));

        var score = usage.MeasureSharedSupports(left, right);

        Assert.Equal(2.0 / 3, score.Value, 12);
        Assert.Equal("supports=[10:3] evidence=2", score.Details);
        Assert.Equal(score, usage.MeasureSharedSupports(right, left));
    }

    [Fact]
    public void NearParallelToleranceDoesNotMakePairOrderAffectCounts()
    {
        var usage = new SupportUsage();
        static XYZ Direction(double degrees)
        {
            double radians = degrees * Math.PI / 180;
            return new XYZ(Math.Cos(radians), Math.Sin(radians), 0);
        }
        DimLine left = Line(1, Direction(0), 10), right = Line(2, Direction(0.09), 10);
        usage.Add(left);
        usage.Add(right);
        usage.Add(Line(3, Direction(-0.09), 10));
        usage.Add(Line(4, Direction(0.045), 10));

        Assert.Equal("supports=[10:3] evidence=2", usage.MeasureSharedSupports(left, right).Details);
        Assert.Equal(usage.MeasureSharedSupports(left, right), usage.MeasureSharedSupports(right, left));
    }

    [Fact]
    public void RemovingParentsAndAddingMergedLineReducesLiveSupportCount()
    {
        var usage = new SupportUsage();
        DimLine[] lines = [.. Enumerable.Range(1, 5).Select(id => Line(id, XYZ.BasisX, 10))];
        foreach (DimLine line in lines)
        {
            usage.Add(line);
        }
        Assert.Equal(0.8, usage.MeasureSharedSupports(lines[2], lines[3]).Value);

        usage.Remove(lines[0]);
        usage.Remove(lines[1]);
        DimLine merged = Line(6, XYZ.BasisX, 10, 10);
        usage.Add(merged);

        Assert.Equal(0.75, usage.MeasureSharedSupports(lines[2], lines[3]).Value);
        Assert.Equal("supports=[10:4] evidence=3", usage.MeasureSharedSupports(merged, lines[4]).Details);
        usage.Remove(merged);
        Assert.Equal("supports=[10:3] evidence=2", usage.MeasureSharedSupports(lines[2], lines[3]).Details);
    }

    [Fact]
    public void BonusCountsInPairMinimumWithoutCompensatingForBadMergeResult()
    {
        using var minimums = PairMinScoreScope.Legacy();
        var line = new DimLineScore(1, 1, 1, double.PositiveInfinity);
        var below = new DimPairScore(3, 0, 0);
        DimPairScore enough = below with { Common = 0.5 };
        DimLineScore goodMerge = line with { Length = 2.5 };

        Assert.StartsWith("pair-score", RoomLineMerger.GetScoreRejectionReason(goodMerge, below));
        Assert.Equal(3.5, enough.Total);
        Assert.Null(RoomLineMerger.GetScoreRejectionReason(goodMerge, enough));
        Assert.StartsWith("merge-score", RoomLineMerger.GetScoreRejectionReason(line, enough));
    }

    [Fact]
    public void MergeLogsSupportCountsBeforeAndAfterReplacingParents()
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter
        {
            Faces = _ => [new([XYZ.Zero], 10, WitnessHost.Crossing)],
            PackingResult = line => MergeAxisScoreTests.F(line, line.OwnBoundaryElementIds.Count == 2 && line.OwnBoundaryElementIds.Any(id => id.Value == 3) ? -1 : 1),
        };
        var context = new DimLineContext(new View(), references, [], [], new TraceIds());
        DimLineJournal.Lines.Clear();

        List<DimLine> merged = RoomLineMerger.MergeAcrossRooms([Line(1, XYZ.BasisX), Line(2, XYZ.BasisX), Line(3, XYZ.BasisX)], context);

        Assert.Single(merged);
        string[] joins = [.. DimLineJournal.Lines.Where(static text => text.Contains("→"))];
        Assert.Equal(2, joins.Length);
        Assert.Contains("Common=1 faces=1 bonus=0.67 supports=[10:3] evidence=2", joins[0]);
        Assert.Contains("Common=1 faces=1 bonus=0.5 supports=[10:2] evidence=1", joins[1]);
    }

    [Fact]
    public void SharedElementMakesCandidateWinOverSmallerTraceId()
    {
        using var pairMin = new PairMinScoreScope();
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], [], new TraceIds());
        DimLineJournal.Lines.Clear();

        RoomLineMerger.MergeAcrossRooms([Line(1, XYZ.BasisX, 10), Line(2, XYZ.BasisX, 20), Line(3, XYZ.BasisX, 10)], context);

        string first = DimLineJournal.Lines.First(static text => text.Contains("→"));
        Assert.Contains("#1+#3", first);
        Assert.Contains("Common=0.5 faces=0 bonus=0.5 supports=[10:2] evidence=1", first);
    }
    private static DimLine Line(int id, XYZ direction, params long[] hosts)
        => new(direction, XYZ.BasisZ.CrossProduct(direction), 0, 10, 0, [])
        {
            TraceId = id,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(id)],
            ReferenceFaces = [.. hosts.Select((host, face) => new FaceKey(host, id, face, 0))],
        };
}

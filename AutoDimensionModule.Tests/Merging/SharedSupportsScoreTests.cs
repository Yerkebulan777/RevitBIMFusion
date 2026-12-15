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
    [InlineData(0, -1)]
    [InlineData(0, 1)]
    [InlineData(10, -1)]
    [InlineData(10, 0.5)]
    public void FastScoreMatchesJournalAfterSupportChanges(double start, double facesShare)
    {
        DimLine left = Line(1, XYZ.BasisX, 10, 10, 20);
        DimLine right = Line(2, XYZ.BasisX, 20, 10) with { AlongMin = start, AlongMax = start + 10 };
        DimLine neighbour = Line(3, XYZ.BasisX, 10);
        var pair = MergeFrame.Create(left, right);
        var usage = new SupportUsage();
        usage.Add(left);
        usage.Add(right);
        Check();
        usage.Add(neighbour);
        Check();
        usage.Remove(neighbour);
        Check();

        void Check()
        {
            DimPairScore full = RoomMergePair.CompletePairScore(default, facesShare, pair, left, right, usage);
            DimPairScore fast = RoomMergePair.CompletePairScore(default, facesShare, pair, left, right, usage, includeDetails: false);
            Assert.Equal(full.Total, fast.Total);
            Assert.Equal(full.Common, fast.Common);
            Assert.NotNull(full.CommonDetails);
            Assert.Null(fast.CommonDetails);
        }
    }

    [Theory]
    [InlineData(0, 2, -1)]
    [InlineData(1, 2, 0)]
    [InlineData(1, 3, 1.0 / 3)]
    [InlineData(1, 5, 0.6)]
    [InlineData(2, 2, 1.0 / 3)]
    [InlineData(2, 5, 7.0 / 9)]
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

        Assert.Equal(0, score.Value);
        Assert.Equal("supports=[10:2] evidence=1", score.Details);
        Assert.Equal(-1, DimPairScore.SharedFacesShare(left.ReferenceFaces, right.ReferenceFaces));
    }

    [Fact]
    public void UnconfirmedElementIdsDoNotGiveSupportBonus()
    {
        var usage = new SupportUsage();
        DimLine left = Line(1, XYZ.BasisX) with { DimensionElementIds = [10], Adopted = new Dictionary<long, string> { [10] = "reach" } };
        DimLine right = Line(2, XYZ.BasisX) with { DimensionElementIds = [10] };
        usage.Add(left);
        usage.Add(right);

        Assert.Equal(-1, usage.MeasureSharedSupports(left, right).Value);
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

        Assert.Equal(1.0 / 3, score.Value, 12);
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
        Assert.Equal(0.6, usage.MeasureSharedSupports(lines[2], lines[3]).Value, 12);

        usage.Remove(lines[0]);
        usage.Remove(lines[1]);
        DimLine merged = Line(6, XYZ.BasisX, 10, 10);
        usage.Add(merged);

        Assert.Equal(0.5, usage.MeasureSharedSupports(lines[2], lines[3]).Value);
        Assert.Equal("supports=[10:4] evidence=3", usage.MeasureSharedSupports(merged, lines[4]).Details);
        usage.Remove(merged);
        Assert.Equal("supports=[10:3] evidence=2", usage.MeasureSharedSupports(lines[2], lines[3]).Details);
    }

    [Fact]
    public void BonusCountsInPairMinimum()
    {
        using var minimums = PairMinScoreScope.Legacy();
        var line = new DimLineScore(1, 1, double.PositiveInfinity);
        var below = new DimPairScore(3, 0);
        DimPairScore enough = below with { Common = 0.5 };
        DimLineScore goodMerge = line with { Mass = 2.5 };

        Assert.StartsWith("pair-score", MergeScoreGate.Evaluate(goodMerge, below)?.Text);
        Assert.Equal(3.5, enough.Total);
        Assert.Null(MergeScoreGate.Evaluate(goodMerge, enough)?.Text);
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

        DimLine one = Line(1, XYZ.BasisX, 10);
        DimLine two = Line(2, XYZ.BasisX, 10);
        DimLine three = Line(3, XYZ.BasisX, 10);
        List<DimLine> merged = RoomLineMerger.MergeAcrossRooms([one, two, three], context);

        Assert.Single(merged);
        Assert.Equal(2, DimLineJournal.Lines.Count(static text => text.Contains("→")));
        Assert.Contains("bonus=0.33 supports=[10:3] evidence=2", MergePairFactors.Of(one, two, pass: [one, two, three]).FormatFactors());
        Assert.Contains("bonus=0 supports=[10:2] evidence=1", MergePairFactors.Of(merged[0], three, pass: [merged[0], three]).FormatFactors());
    }

    [Fact]
    public void SharedElementMakesCandidateWinOverSmallerTraceId()
    {
        using var pairMin = new PairMinScoreScope();
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], [], new TraceIds());
        DimLineJournal.Lines.Clear();

        DimLine one = Line(1, XYZ.BasisX, 10);
        DimLine two = Line(2, XYZ.BasisX, 20);
        DimLine three = Line(3, XYZ.BasisX, 10);
        RoomLineMerger.MergeAcrossRooms([one, two, three], context);

        string first = DimLineJournal.Lines.First(static text => text.Contains("→"));
        Assert.Contains("#1+#3", first);
        Assert.Contains("Common=0 faces=-1 bonus=0 supports=[10:2] evidence=1", MergePairFactors.Of(one, three, pass: [one, two, three]).FormatFactors());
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

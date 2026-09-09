using System.Diagnostics;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;
public class LabelBatchLayoutTests
{
    [Fact]
    public void CandidatesPreserveBaselineAndShelf()
    {
        var label = Label(1, 0, 0, 0.5);
        var candidates = LabelCandidates.Build(label, 2, 48);
        Assert.Equal(48, candidates.Count);
        Assert.All(candidates, candidate =>
        {
            Assert.True(candidate.HasLeader);
            Assert.Equal(label.Width, (candidate.End - candidate.Elbow).Length, 8);
            Assert.True(candidate.Envelope.Intersects(candidate.Box));
            Assert.Equal(label.Origin, candidate.Origin);
        });
        Assert.Contains(candidates, candidate => candidate.Position.Y > 0);
        Assert.Contains(candidates, candidate => candidate.Position.Y < 0);
        Assert.True(candidates.Max(candidate => candidate.Row) >= 8);
    }

    [Fact]
    public void BottomOffsetExtendsBoxBelowTextPosition()
    {
        var label = Label(1, 0, 0, 10) with
        {
            BottomOffset = 0.4
        };
        var candidate = LabelCandidates.Default(label);
        Assert.Equal(-0.55, candidate.Box.MinY, 8);
        Assert.Equal(0.75, candidate.Box.MaxY, 8);
    }

    [Fact]
    public void ThousandSparseLabelsNeedNoSearch()
    {
        var labels = Enumerable.Range(0, 1000).Select(i => Label(i, i * 100, 0, 10)).ToArray();
        var timer = Stopwatch.StartNew();
        var result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.VisitedNodes);
        Assert.All(result.Placements, candidate => Assert.False(candidate!.HasLeader));
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5), $"Sparse layout took {timer.Elapsed}.");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(12)]
    public void ShortRunIsCompletelyCollisionFree(int count)
    {
        var labels = Enumerable.Range(0, count).Select(i => Label(i, i * 0.7, 0, 0.7) with { ChainId = 0, Sequence = i }).ToArray();
        var result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        AssertClear(result);
    }

    [Fact]
    public void PerpendicularCornerIsSolvedTogether()
    {
        LayoutLabel[] labels = [Label(0, 0, 0, 0.7), Label(1, 0.7, 0, 0.7) with
        {
            ChainId = 0,
            Sequence = 1
        }, Label(2, -1, -0.7, 0.7) with
        {
            Along = new LabelPoint(0, 1),
            Normal = new LabelPoint(-1, 0)
        }, Label(3, -1, -1.4, 0.7) with
        {
            Along = new LabelPoint(0, 1),
            Normal = new LabelPoint(-1, 0),
            ChainId = 2,
            Sequence = 1
        }, ];
        var result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        AssertClear(result);
    }

    [Fact]
    public void InputOrderDoesNotChangeSparsePositions()
    {
        var labels = Enumerable.Range(0, 30).Select(i => Label(i, i * 100, 0, 10)).ToArray();
        var forward = Run(labels);
        var reverse = Run(labels.AsEnumerable().Reverse().ToArray());
        for (var i = 0; i < labels.Length; i++)
        {
            LabelCandidate? expected = forward.Placements[i];
            LabelCandidate? actual = reverse.Placements[labels.Length - i - 1];
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void BlockedGroupRetainsDefaultsAsUnresolved()
    {
        LayoutLabel[] labels = [Label(0, 0, 0, 0.7), Label(1, 0.7, 0, 0.7), Label(2, 100, 0, 10)];
        IReadOnlyList<LabelBox> blocked = new[]
        {
            new LabelBox(-20, -20, 20, 20)
        };
        IReadOnlyList<IReadOnlyList<LabelBox>> obstacles = new[]
        {
            blocked,
            blocked,
            blocked
        };
        var result = LabelBatchLayout.Run(labels, obstacles, TimeSpan.FromMilliseconds(500));
        Assert.Equal(2, result.UnresolvedCount);
        Assert.Null(result.Placements[0]);
        Assert.Null(result.Placements[1]);
        Assert.NotNull(result.Placements[2]);
    }

    [Fact]
    public void OversizedSpatialQueriesAreCompleteAndUnique()
    {
        var index = new LabelSpatialIndex(1);
        index.Add(0, new LabelBox(-1000, -1000, 1000, 1000));
        index.Add(1, new LabelBox(0, 0, 2, 2));
        var hits = new List<int>();
        index.Visit(new LabelBox(0, 0, 3, 3), id =>
        {
            hits.Add(id);
            return true;
        });
        Assert.Equal(new[] { 0, 1 }, hits.OrderBy(id => id));
        hits.Clear();
        index.Visit(new LabelBox(-2000, -2000, 2000, 2000), id =>
        {
            hits.Add(id);
            return true;
        });
        Assert.Equal(new[] { 0, 1 }, hits.OrderBy(id => id));
    }

    private static LayoutLabel Label(int id, double x, double y, double length)
    {
        var origin = new LabelPoint(x, y);
        return new LayoutLabel(id, id, 0, length, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
    }

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels)
    {
        IReadOnlyList<LabelBox> empty = Array.Empty<LabelBox>();
        var obstacles = Enumerable.Repeat(empty, labels.Count).ToArray();
        return LabelBatchLayout.Run(labels, obstacles, TimeSpan.FromMilliseconds(500));
    }

    private static void AssertClear(LabelLayoutResult result)
    {
        for (var i = 0; i < result.Placements.Length; i++)
        {
            for (var j = 0; j < i; j++)
            {
                Assert.False(LabelGeometry.Conflicts(result.Placements[i]!, result.Placements[j]!));
            }
        }
    }
}

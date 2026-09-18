using System.Diagnostics;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;
using Xunit.Abstractions;

namespace AutoDimensionModule.Tests;

public sealed class LabelLayoutPerformanceTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(500)]
    [InlineData(2000)]
    public void IndependentShortsStopAtFirstCandidate(int count)
    {
        LayoutLabel[] labels = Enumerable.Range(0, count).Select(i => Label(i, i * 40, 0, false)).ToArray();
        IReadOnlyList<LabelBox> walls = Enumerable.Range(0, count).Select(i => new LabelBox(i * 40, 100, i * 40 + 10, 110)).ToArray();
        var watch = Stopwatch.StartNew();
        LabelLayoutResult result = Run(labels, walls);
        output.WriteLine($"labels={count} elapsed={watch.Elapsed.TotalMilliseconds:F1}ms candidates={result.CandidateCount} static={result.ObstacleChecks} placed={result.PlacedConflictChecks} oversized={result.OversizedObstacleCount}");
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.CandidateCount <= count * 2, $"Created {result.CandidateCount} candidates for {count} labels");
        Assert.Equal(0, result.ObstacleChecks);
        Assert.Equal(0, result.PlacedConflictChecks);
    }

    [Fact]
    public void ThousandsOfFitsShareStaticIndexIncludingOversizedObstacle()
    {
        const int count = 4000;
        LayoutLabel[] labels = Enumerable.Range(0, count).Select(i => Label(i, i * 40, 0, true)).ToArray();
        IReadOnlyList<LabelBox> walls = Enumerable.Range(0, count)
            .Select(i => new LabelBox(i * 40, 100, i * 40 + 10, 110))
            .Append(new LabelBox(-100000, 1000, 100000, 2000)).ToArray();
        var watch = Stopwatch.StartNew();
        LabelLayoutResult result = Run(labels, walls);
        output.WriteLine($"FIT labels={count} elapsed={watch.Elapsed.TotalMilliseconds:F1}ms created={result.CandidateCount} static={result.ObstacleChecks} placed={result.PlacedConflictChecks}");
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(count, result.CandidateCount);
        Assert.Equal(0, result.ObstacleChecks);
        Assert.Equal(0, result.PlacedConflictChecks);
        Assert.Equal(1, result.OversizedObstacleCount);
        Assert.All(result.Placements, candidate => Assert.False(candidate!.HasLeader));
    }

    [Fact]
    public void FitDoesNotProbeObstaclesWhenStayingAtStaff()
    {
        LabelLayoutResult result = Run([Label(0, 0, 0, true)], [new LabelBox(-10000, -10000, 10000, 10000)]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.False(result.Placements[0]!.HasLeader);
        Assert.Equal(0, result.ObstacleChecks);
        Assert.Equal(1, result.OversizedObstacleCount);
    }

    [Fact]
    public void IncrementalIndexFindsEveryExactConflictIncludingLeaders()
    {
        var index = new PlanXyIndex(LabelLayoutConfig.SpatialCellSize(1));
        var placed = new List<LabelCandidate>();
        var random = new Random(881);
        for (int i = 0; i < 250; i++)
        {
            LayoutLabel label = Label(i, random.Next(-20, 20), random.Next(-20, 20), false) with
            {
                RowPitch = i % 11 == 0 ? 10000 : 1,
                Along = i % 2 == 0 ? new LabelPoint(1, 0) : new LabelPoint(0, 1),
                Normal = i % 2 == 0 ? new LabelPoint(0, 1) : new LabelPoint(-1, 0)
            };
            LabelCandidate candidate = LabelCandidates.Build(label, new LabelRole(LabelKind.InnerShort, AlongEscape.None))[i % 20];
            var found = new HashSet<int>();
            _ = index.Visit(candidate.Envelope.Expand(LabelLayoutConfig.GeometryToleranceFt).ToXy(), id =>
            {
                Assert.True(found.Add(id));
                return true;
            });
            for (int j = 0; j < placed.Count; j++)
            {
                if (LabelGeometry.Conflicts(candidate, placed[j]))
                {
                    Assert.Contains(j, found);
                }
            }
            index.Add(i, candidate.Envelope.ToXy());
            placed.Add(candidate);
        }
        Assert.True(index.OversizedCount > 0);
    }

    [Fact]
    public void GreedyMatchesExhaustiveReference()
    {
        var random = new Random(7319);
        for (int sample = 0; sample < 12; sample++)
        {
            LayoutLabel[] labels = Enumerable.Range(0, 80).Select(i => Label(i, random.Next(25) * 3, random.Next(8) * 5, i % 3 == 0) with
            {
                ChainId = i / 8, Sequence = i % 8,
                Along = i / 8 % 2 == 0 ? new LabelPoint(1, 0) : new LabelPoint(0, 1),
                Normal = i / 8 % 2 == 0 ? new LabelPoint(0, 1) : new LabelPoint(-1, 0)
            }).ToArray();
            IReadOnlyList<LabelBox> walls = Enumerable.Range(0, 15).Select(_ =>
            {
                double x = random.Next(25) * 3;
                double y = random.Next(8) * 5;
                return new LabelBox(x, y, x + 1, y + 4);
            }).ToArray();
            Assert.Equal(Reference(labels, walls), Run(labels, walls).Placements);
        }
    }

    [Fact]
    public void DisjointPinnedLabelsAreBothPlaced()
    {
        LayoutLabel[] labels = [Label(0, 10, 0, true), Label(1, 0, 100, true) with { ChainId = 0, Sequence = 1 }];
        LabelLayoutResult result = Run(labels, []);
        Assert.NotNull(result.Placements[0]);
        Assert.NotNull(result.Placements[1]);
    }

    private static LabelCandidate?[] Reference(LayoutLabel[] labels, IReadOnlyList<LabelBox> walls)
    {
            LabelRole[] roles = LabelClassifier.Classify(labels);
            LabelCandidate[] defaults = labels.Select(LabelCandidates.Default).ToArray();
            var wall = new CrossingWallBind[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                LabelRole role = roles[i];
                wall[i] = LabelCrossingWall.Bind(labels, i, defaults[i].Box, walls, ref role);
                roles[i] = role;
            }
        int[] order = Enumerable.Range(0, labels.Length)
            .OrderByDescending(i => LabelClassifier.IsFit(labels[i]))
            .ThenBy(i => labels[i].ChainId)
            .ThenBy(i => labels[i].Sequence)
            .ThenBy(i => i)
            .ToArray();
        var placed = new List<LabelCandidate>();
        var result = new LabelCandidate?[labels.Length];
        foreach (int i in order)
        {
            if (LabelClassifier.IsFit(labels[i]))
            {
                result[i] = defaults[i];
                placed.Add(defaults[i]);
                continue;
            }

            var cache = new Dictionary<string, LabelCandidate> { [defaults[i].CandidateKey] = defaults[i] };
            LabelCandidate? chosen = LabelCandidates.Enumerate(labels[i], roles[i], LabelSearchRange.All, cache)
                .Where(candidate => !walls.Any(box => candidate.Box.Intersects(box))
                    && wall[i].Allows(candidate.Position.Dot(labels[i].Along)))
                .Take(LabelLayoutConfig.MaxCandidatesPerLabel)
                .FirstOrDefault(candidate => !placed.Any(other => LabelGeometry.Conflicts(candidate, other)));
            result[i] = chosen;
            if (chosen is not null)
            {
                placed.Add(chosen);
            }
        }
        return result;
    }

    private static LabelLayoutResult Run(LayoutLabel[] labels, IReadOnlyList<LabelBox> walls) =>
        LabelBatchLayout.Run(labels, Enumerable.Repeat(walls, labels.Length).ToArray(), TimeSpan.FromSeconds(30));

    private static LayoutLabel Label(int id, double x, double y, bool fit) =>
        new(id, id, 0, fit ? 10 : 0.7, new LabelPoint(x, y), new LabelPoint(x, y), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: $"p{id}");
}

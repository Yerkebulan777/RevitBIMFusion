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
        IReadOnlyList<XyBox> walls = Enumerable.Range(0, count).Select(i => new XyBox(i * 40, 100, i * 40 + 10, 110)).ToArray();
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
        IReadOnlyList<XyBox> walls = Enumerable.Range(0, count)
            .Select(i => new XyBox(i * 40, 100, i * 40 + 10, 110))
            .Append(new XyBox(-100000, 1000, 100000, 2000)).ToArray();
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
    public void IncrementalIndexFindsEveryExactConflictIncludingLeaders()
    {
        var index = new PlanXyIndex(LabelLayoutConfig.SpatialCellSize(1));
        var placed = new List<LabelCandidate>();
        var random = new Random(881);
        for (int i = 0; i < 250; i++)
        {
            LayoutLabel label = Label(i, random.Next(-20, 20), random.Next(-20, 20), false) with
            {
                Height = (i % 11 == 0 ? 10000 : 1) / LabelLayoutConfig.RowPitchHeightFactor,
                Along = i % 2 == 0 ? new LabelPoint(1, 0) : new LabelPoint(0, 1),
                Normal = i % 2 == 0 ? new LabelPoint(0, 1) : new LabelPoint(-1, 0)
            };
            LabelCandidate candidate = LabelCandidates.Build(label, new LabelRole(LabelKind.RowShort, AlongDirection.None))[i % 20];
            var found = new HashSet<int>();
            _ = index.Visit(candidate.Envelope.Expand(LabelLayoutConfig.GeometryTolerance), id =>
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
            index.Add(i, candidate.Envelope);
            placed.Add(candidate);
        }
        Assert.True(index.OversizedCount > 0);
    }

    [Fact]
    public void GreedyMatchesExhaustiveReference()
    {
        var random = new Random(7319);
        LayoutLabel[] labels = Enumerable.Range(0, 80).Select(i => Label(i, random.Next(25) * 3, random.Next(8) * 5, i % 8 is 0 or 4) with
        {
            ChainId = i / 8, Sequence = i % 8,
            // Длинные короче порога линии: край группы идёт только в ряды, соседа на линии эталон не моделирует.
            Length = i % 8 is 0 or 4 ? 5 : 0.7,
            Along = i / 8 % 2 == 0 ? new LabelPoint(1, 0) : new LabelPoint(0, 1),
            Normal = i / 8 % 2 == 0 ? new LabelPoint(0, 1) : new LabelPoint(-1, 0)
        }).ToArray();
        // Эталон проверяет общий поиск, без отдельного правила сдвинутого края: края закреплены свободными Fit.
        labels = [.. labels, .. Enumerable.Range(0, 10).SelectMany(chain => new[]
        {
            Label(80 + chain * 2, 1000 + chain * 100, 1000, true) with { ChainId = chain, Sequence = -1 },
            Label(81 + chain * 2, 1050 + chain * 100, 1000, true) with { ChainId = chain, Sequence = 8 },
        })];
        IReadOnlyList<XyBox> walls = Enumerable.Range(0, 15).Select(_ =>
        {
            double x = random.Next(25) * 3;
            double y = random.Next(8) * 5;
            return new XyBox(x, y, x + 1, y + 4);
        }).ToArray();
        // Группы по три: пар нет, повтор напарника (LabelBatchLayout.TryBeside) не участвует — эталон его не моделирует.
        Assert.All(LabelClassifier.Classify(labels), role => Assert.Equal(-1, role.GroupPartnerIndex));
        Assert.Equal(Reference(labels, walls), Run(labels, walls).Placements);
    }

    private static LabelCandidate?[] Reference(LayoutLabel[] labels, IReadOnlyList<XyBox> walls)
    {
        LabelQuad[] quads = [.. walls.Select(LabelQuad.FromBox)];
        LabelRole[] roles = LabelClassifier.Classify(labels);
        LabelCandidate[] defaults = labels.Select(LabelCandidates.Default).ToArray();
        int[] order = Enumerable.Range(0, labels.Length)
            .OrderByDescending(i => LabelClassifier.IsFit(labels[i]))
            .ThenBy(i => labels[i].ChainId)
            .ThenBy(i => roles[i].AlongPreference == AlongDirection.Negative)
            .ThenBy(i => roles[i].AlongPreference == AlongDirection.Negative ? labels[i].Sequence : -labels[i].Sequence)
            .ThenBy(i => i)
            .ToArray();
        var placed = new List<LabelCandidate>();
        var result = new LabelCandidate?[labels.Length];
        foreach (int i in order)
        {
            var cache = new Dictionary<string, LabelCandidate> { [defaults[i].CandidateKey] = defaults[i] };
            LabelCandidate? chosen = LabelCandidates.Enumerate(labels[i], roles[i], cache)
                .FirstOrDefault(candidate =>
                    !quads.Any(wall => candidate.Frame.Intersects(wall))
                    && !placed.Any(other => LabelGeometry.Conflicts(candidate, other)));
            if (chosen is null && LabelClassifier.IsFit(labels[i]))
            {
                chosen = defaults[i];
            }

            result[i] = chosen;
            if (chosen is not null)
            {
                placed.Add(chosen);
            }
        }
        return result;
    }

    private static LabelLayoutResult Run(LayoutLabel[] labels, IReadOnlyList<XyBox> walls)
    {
        IReadOnlyList<LabelQuad> quads = [.. walls.Select(LabelQuad.FromBox)];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(quads, labels.Length).ToArray());
    }

    private static LayoutLabel Label(int id, double x, double y, bool fit) =>
        new(id, id, 0, fit ? 10 : 0.7, new LabelPoint(x, y), new LabelPoint(x, y), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: $"p{id}");
}

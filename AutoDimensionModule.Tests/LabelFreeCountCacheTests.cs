using System.Diagnostics;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;
using Xunit.Abstractions;

namespace AutoDimensionModule.Tests;

public sealed class LabelFreeCountCacheTests(ITestOutputHelper output)
{
    [Fact]
    public void CandidateCacheRechecksChangedObstaclesAndRoomRules()
    {
        LayoutLabel[] labels = [Label(0, 0), Label(1, 0.05)];
        IReadOnlyList<LabelQuad>[] empty = [[], []];
        var cache = new LabelBatchLayout.CandidateCache();
        _ = LabelBatchLayout.ArrangeLabels(labels, empty, cache: cache);

        IReadOnlyList<LabelQuad>[] obstacles = [OnlyAllow(labels[0], 0.325), []];
        LabelLayoutResult expected = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        LabelLayoutResult actual = LabelBatchLayout.ArrangeLabels(labels, obstacles, cache: cache);
        AssertSame(expected, actual);
        Assert.Equal(expected.CandidateCount, actual.CandidateCount);

        LayoutLabel[] roomChanged = [labels[0] with { StaysInRoom = static point => point.Y > 0 }, labels[1]];
        expected = LabelBatchLayout.ArrangeLabels(roomChanged, obstacles);
        actual = LabelBatchLayout.ArrangeLabels(roomChanged, obstacles, cache: cache);
        AssertSame(expected, actual);
        Assert.Equal(expected.CandidateCount, actual.CandidateCount);
    }

    [Fact]
    public void SixHundredSeparatedCandidatePoolsReuseTheirFreeCounts()
    {
        const int count = 600;
        LayoutLabel[] labels = [.. Enumerable.Range(0, count).Select(i => Label(i, i * 2))];
        IReadOnlyList<LabelQuad> wall = [LabelQuad.FromBox(new XyBox(-10, -0.001, count * 2 + 10, 0.001))];
        IReadOnlyList<LabelQuad>[] obstacles = [.. Enumerable.Repeat(wall, count)];
        var watch = Stopwatch.StartNew();
        LabelLayoutResult cached = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        double cachedMs = watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        LabelLayoutResult control = LabelBatchLayout.ArrangeLabels(labels, obstacles, reuseFreeCounts: false);
        output.WriteLine($"600-label synthetic: cached={cachedMs:F1}ms hits={cached.ObstacleHits} placed={cached.PlacedConflictChecks} candidates={cached.CandidateCount}; recompute={watch.Elapsed.TotalMilliseconds:F1}ms hits={control.ObstacleHits} placed={control.PlacedConflictChecks} candidates={control.CandidateCount}");
        AssertSame(control, cached);
        // Каждая позиция проверяется по неподвижным препятствиям один раз: вторая волна берёт кеш.
        Assert.Equal(count * 11, cached.ObstacleHits);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.37, 0)]
    [InlineData(1.2, 10000000)]
    public void RandomMixedChainsMatchFullRecomputation(double angle, double translation)
    {
        for (int seed = 0; seed < 64; seed++)
        {
            var random = new Random(8361 + seed);
            var labels = new List<LayoutLabel>();
            for (int chain = 0; chain < 4; chain++)
            {
                double x = random.NextDouble() * 10, y = random.NextDouble() * 3;
                double sign = chain % 2 == 0 ? 1 : -1;
                for (int sequence = 0; sequence < 6; sequence++)
                {
                    double length = random.Next(4) == 0 ? 10 : random.Next(2) == 0 ? 0.1 : 0.7;
                    if (sequence == 3 && seed % 3 == 0)
                    {
                        length = labels[^1].Length + 1e-14;
                    }
                    var position = new LabelPoint(x + length / 2, y);
                    labels.Add(new LayoutLabel(labels.Count, chain, sequence, length, position, position,
                        new LabelPoint(1, 0), new LabelPoint(0, sign), 0.411, 0.137,
                        ChainKey: $"random{chain}", CharCount: random.Next(2, 4))
                    {
                        StaysInRoom = seed % 4 == 0 ? null : point => point.Y > -1 && point.Y < 2,
                        RoomAlong = sequence % 2 == 0 ? AlongDirection.Negative : AlongDirection.Positive,
                    });
                    x += length;
                }
            }
            IReadOnlyList<LabelQuad> walls = [.. Enumerable.Range(0, 8).Select(_ =>
                LabelQuad.FromBox(XyBox.Around(random.NextDouble() * 25, random.NextDouble() * 4, 0.1)))];
            IReadOnlyList<LabelQuad>[] obstacles = [.. labels.Select(_ => walls)];
            CheckTransformed([.. labels], obstacles, angle, translation);
        }
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.53, 1000000)]
    public void RepairInvalidatesTheRemovedAndInsertedBlockers(double angle, double translation)
    {
        LayoutLabel[] labels = [Label(0, 0), Label(1, -0.325), Label(2, 0), Label(3, 0.325), Label(4, 0.7)];
        IReadOnlyList<LabelQuad>[] obstacles =
        [OnlyAllow(labels[0], 0, 0.325), OnlyAllow(labels[1], -0.325, 0),
            OnlyAllow(labels[2], 0, -0.325), OnlyAllow(labels[3], 0.325, 0.65, 0), OnlyAllow(labels[4], 0.7, 1.025, 0.375)];
        LabelLayoutResult result = CheckTransformed(labels, obstacles, angle, translation);
        Assert.Contains(result.Traces!, trace => trace.SwappedWith >= 0);
    }

    [Fact]
    public void UnresolvedDefaultInsertionInvalidatesOtherPools()
    {
        LayoutLabel first = Label(0, 0) with { Length = 0.07, Width = 0.1 };
        LayoutLabel[] labels = [first, Label(1, 0.15) with { Length = 0.07, Width = 0.1 }, Label(2, 0.3)];
        LabelRole role = LabelClassifier.ClassifyLabels([first])[0];
        LabelQuad[] walls = [.. LabelCandidates.BuildCandidates(first, role).Select(candidate => candidate.Frame)];
        LabelLayoutResult result = CheckTransformed(labels, [walls, walls, []], 0, 0);
        Assert.Null(result.Placements[0]);
        Assert.Contains(result.Traces![1].Slots!, rejection => rejection.Blocker == 0);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.7, 1000000)]
    public void MovedEdgeAcrossLongFitAndMaxRowHerringboneMatchTheControl(double angle, double translation)
    {
        LayoutLabel[] labels =
        [
            LargeLabel(0, -1, 0, 1000, 0),
            LargeLabel(1, 0, 0, 1000, 0),
            .. Enumerable.Range(0, 12).Select(i => LargeLabel(i + 2, 0, i + 1, 0.7, 500 + i * 0.7)),
            LargeLabel(14, 1, 0, 0.7, 501) with { Normal = new LabelPoint(0, -1) },
        ];
        IReadOnlyList<LabelQuad>[] obstacles = [.. labels.Select(static _ => (IReadOnlyList<LabelQuad>)[])];
        CheckTransformed(labels, obstacles, angle, translation);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.31, 1000000)]
    public void BlockedPartnerRescueAndStackColumnsMatchTheControl(double angle, double translation)
    {
        LayoutLabel[] labels =
        [LargeLabel(0, 0, 0, 0.7, 10), LargeLabel(1, 0, 1, 0.9, 10.7), LargeLabel(2, 0, 2, 5, 20),
            .. Enumerable.Range(0, 8).Select(i => LargeLabel(i + 3, 1, i, 0.7, 8 + i * 0.7))];
        IReadOnlyList<LabelQuad> wall = [LabelQuad.FromBox(new XyBox(11.5, -100, 1000, 100))];
        IReadOnlyList<LabelQuad>[] obstacles = [.. labels.Select(_ => wall)];
        CheckTransformed(labels, obstacles, angle, translation);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.43, 1000000)]
    public void ColumnSwapInvalidatesBothChangedPlacements(double angle, double translation)
    {
        LayoutLabel[] labels =
        [LargeLabel(0, 0, 0, 10, 0), LargeLabel(1, 0, 1, 0.7, 8),
            LargeLabel(2, 0, 2, 0.7, 8.7), LargeLabel(3, 0, 3, 0.7, 9.4)];
        labels = [.. labels.Select(label => label with { Width = label.Id == 3 ? 3 : 1, CharCount = 2 })];
        labels[2] = labels[2] with { Origin = labels[3].Origin };
        IReadOnlyList<LabelQuad>[] obstacles = [[], [], [], [LabelQuad.FromBox(new XyBox(-100, -0.1, 100, 0.1))]];
        LabelCandidate locked = LabelBatchLayout.ArrangeLabels(labels, obstacles).Placements[3]!;
        Assert.True(locked.Row > 0);
        obstacles[2] = [.. Enumerable.Range(locked.Row + 1, LabelLayoutConfig.MaxRows - locked.Row).Select(row =>
        {
            LabelQuad frame = LabelCandidates.CreateColumnCandidate(labels[2], locked, row).Frame;
            return LabelQuad.FromBox(XyBox.Around(frame.Center.X - frame.HalfWidth + 0.01, frame.Center.Y, 0.005));
        })];
        labels = [.. labels,
            Label(4, locked.Position.X) with { DefaultPosition = locked.Frame.Center, Origin = locked.Frame.Center },
            Label(5, locked.Position.X) with { DefaultPosition = locked.Frame.Center + new LabelPoint(0, 1.5), Origin = locked.Frame.Center + new LabelPoint(0, 1.5) }];
        obstacles = [.. obstacles, [], []];
        LabelLayoutResult result = CheckTransformed(labels, obstacles, angle, translation);
        Assert.Equal(3, result.Traces![2].SwappedWith);
        Assert.Equal(2, result.Traces[3].SwappedWith);
        Assert.True(result.Traces[4].Rank > result.Traces[2].Rank);
        Assert.True(result.Traces[5].Rank > result.Traces[2].Rank);
    }

    private static LayoutLabel LargeLabel(int id, int chain, int sequence, double length, double x) =>
        new(id, chain, sequence, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: $"large{chain}", CharCount: 3);

    private static LabelQuad[] OnlyAllow(LayoutLabel label, params double[] x)
    {
        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.BuildCandidates(label, new LabelRole(LabelKind.Fit, AlongDirection.None));
        return [.. candidates.Where(candidate => candidate.Row != 0 || !x.Any(value => Math.Abs(value - candidate.Position.X) < 1e-8)).Select(candidate => candidate.Frame)];
    }

    private static LabelLayoutResult CheckTransformed(LayoutLabel[] labels, IReadOnlyList<LabelQuad>[] obstacles, double angle, double translation)
    {
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        LabelPoint Rotate(LabelPoint point) => new(point.X * cos - point.Y * sin, point.X * sin + point.Y * cos);
        LabelPoint Move(LabelPoint point) => Rotate(point) + new LabelPoint(translation, -translation);
        LabelPoint Undo(LabelPoint point)
        {
            LabelPoint local = point - new LabelPoint(translation, -translation);
            return new LabelPoint(local.X * cos + local.Y * sin, -local.X * sin + local.Y * cos);
        }
        labels = [.. labels.Select(label => label with
        {
            Origin = Move(label.Origin), DefaultPosition = Move(label.DefaultPosition),
            Along = Rotate(label.Along), Normal = Rotate(label.Normal),
            StaysInRoom = label.StaysInRoom is { } room ? point => room(Undo(point)) : null,
        })];
        obstacles = [.. obstacles.Select(walls => (IReadOnlyList<LabelQuad>)[.. walls.Select(wall => wall with { Center = Move(wall.Center), Axis = Rotate(wall.Axis) })])];
        LabelLayoutResult cached = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        AssertSame(LabelBatchLayout.ArrangeLabels(labels, obstacles, reuseFreeCounts: false), cached);
        var candidates = new LabelBatchLayout.CandidateCache();
        AssertSame(cached, LabelBatchLayout.ArrangeLabels(labels, obstacles, cache: candidates));
        LabelLayoutResult reused = LabelBatchLayout.ArrangeLabels(labels, obstacles, cache: candidates);
        AssertSame(cached, reused);
        Assert.Equal(cached.CandidateCount, reused.CandidateCount);
        Assert.Equal(cached.ObstacleHits, reused.ObstacleHits);
        LayoutLabel[] moved = [.. labels];
        moved[0] = moved[0] with { Origin = moved[0].Origin + new LabelPoint(0.1, 0.2), DefaultPosition = moved[0].DefaultPosition + new LabelPoint(0.1, 0.2) };
        AssertSame(LabelBatchLayout.ArrangeLabels(moved, obstacles), LabelBatchLayout.ArrangeLabels(moved, obstacles, cache: candidates));
        LayoutLabel[] reversed = [.. Enumerable.Reverse(labels)];
        IReadOnlyList<LabelQuad>[] reversedObstacles = [.. Enumerable.Reverse(obstacles)];
        AssertSame(LabelBatchLayout.ArrangeLabels(reversed, reversedObstacles), LabelBatchLayout.ArrangeLabels(reversed, reversedObstacles, cache: candidates));
        return cached;
    }

    private static LayoutLabel Label(int id, double x) =>
        new(id, id, 0, 1, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 0.04, 0.1, ChainKey: $"cache{id}");

    private static void AssertSame(LabelLayoutResult expected, LabelLayoutResult actual)
    {
        Assert.Equal(expected.UnresolvedCount, actual.UnresolvedCount);
        Assert.Equal(expected.Placements, actual.Placements);
        Assert.Equal(expected.Plans.Count, actual.Plans.Count);
        for (int i = 0; i < expected.Plans.Count; i++)
        {
            Assert.Equal(expected.Plans[i].TextKeys, actual.Plans[i].TextKeys);
            Assert.Equal(expected.Plans[i].Chosen, actual.Plans[i].Chosen);
            Assert.Equal(expected.Plans[i].RejectReason, actual.Plans[i].RejectReason);
        }
        for (int i = 0; i < expected.Placements.Length; i++)
        {
            LabelTrace left = expected.Traces![i], right = actual.Traces![i];
            Assert.Equal(left.Rank, right.Rank);
            Assert.Equal(left.Role, right.Role);
            Assert.Equal(left.SwappedWith, right.SwappedWith);
            Assert.Equal(left.ByObstacle, right.ByObstacle);
            Assert.Equal(left.ByPlaced, right.ByPlaced);
            Assert.Equal(left.ByOtherChain, right.ByOtherChain);
            Assert.Equal(left.Rejected, right.Rejected);
            Assert.Equal(left.Slots, right.Slots);
        }
    }
}

using System.Diagnostics;
using AutoDimensionModule.Services.TextLayout;
using Xunit;
using Xunit.Abstractions;

namespace AutoDimensionModule.Tests;

public sealed class LabelLayoutOptimizationTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EverySearchStageStaysWithinSevenSteps(bool vertical)
    {
        LayoutLabel label = Label(0, 0, 0, vertical);
        LabelRole[] roles =
        [
            new(LabelKind.Fit, AlongEscape.None),
            new(LabelKind.InnerShort, AlongEscape.None),
            new(LabelKind.TerminalShort, AlongEscape.Both)
        ];
        foreach (LabelRole role in roles)
        {
            foreach (LabelSearchRange range in LabelSearchRange.Stages)
            {
                var candidates = LabelCandidates.Unranked(label, role, range);
                double step = role.Kind == LabelKind.TerminalShort ? LabelCandidates.TerminalStep(label) : label.AlongStep;
                Assert.All(candidates, candidate =>
                {
                    LabelPoint displacement = candidate.Position - label.DefaultPosition;
                    Assert.InRange(Math.Abs(displacement.Dot(label.Along)), 0, 7 * step + 1e-9);
                    Assert.InRange(Math.Abs(displacement.Dot(label.Normal)), 0, 7 * label.Pitch + 1e-9);
                });
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void SeventhRowRemainsReachableButEighthRowIsNotSearched(int side)
    {
        LayoutLabel label = Label(0, 0, 0, false) with
        {
            Length = 0.01, Width = 0.1, Height = 0.1, RowPitch = 10, TerminalGap = 20,
            Normal = new LabelPoint(0, side)
        };
        var role = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
        var nearby = new LabelSearchRange("Blocked", 12, 6, 12, 96);
        LabelBox[] blocked = LabelCandidates.Unranked(label, role, nearby)
            .Select(c => new LabelBox(c.Box.MinX + 0.01, c.Box.MinY + 0.04, c.Box.MaxX - 0.01, c.Box.MaxY - 0.01))
            .ToArray();
        var result = LabelBatchLayout.Run([label], [blocked], TimeSpan.FromSeconds(5));
        LabelCandidate candidate = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(7, candidate.Row);
        var allSeven = LabelCandidates.Unranked(label, role, nearby with { MaxTerminalRows = 7 })
            .Select(c => new LabelBox(c.Box.MinX + 0.01, c.Box.MinY + 0.04, c.Box.MaxX - 0.01, c.Box.MaxY - 0.01))
            .ToArray();
        var exhausted = LabelBatchLayout.Run([label], [allSeven], TimeSpan.FromSeconds(5));
        Assert.Equal(1, exhausted.UnresolvedCount);
        Assert.Null(exhausted.Placements[0]);
        Assert.Equal(LabelRejectReason.ObstacleBlocked, Assert.Single(exhausted.Records).RejectReason);
    }
    [Theory]
    [InlineData(17)]
    [InlineData(93)]
    [InlineData(411)]
    public void SpatialGroupsMatchExhaustiveConflicts(int seed)
    {
        var random = new Random(seed);
        for (int sample = 0; sample < 20; sample++)
        {
            var labels = new LayoutLabel[12];
            var pools = new IReadOnlyList<LabelCandidate>[labels.Length];
            var defaults = new LabelCandidate[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                bool vertical = i % 2 == 0;
                labels[i] = Label(i, random.Next(6) * 18, random.Next(6) * 18, vertical)
                    with { ChainId = i % 4, Sequence = i / 4, OrderTolerance = 0.1 };
                defaults[i] = LabelCandidates.Default(labels[i]);
                var role = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
                pools[i] = i % 5 == 0 ? [] : LabelCandidates.Build(labels[i], role);
            }

            var reachable = new bool[labels.Length, labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                reachable[i, i] = true;
                for (int j = i + 1; j < labels.Length; j++)
                {
                    bool conflict = pools[i].Append(defaults[i]).Any(a =>
                        pools[j].Append(defaults[j]).Any(b => LabelGeometry.Blocks(a, b)));
                    reachable[i, j] = reachable[j, i] = conflict;
                }
            }

            for (int k = 0; k < labels.Length; k++)
            {
                for (int i = 0; i < labels.Length; i++)
                {
                    for (int j = 0; j < labels.Length; j++)
                    {
                        reachable[i, j] |= reachable[i, k] && reachable[k, j];
                    }
                }
            }

            long checks = 0;
            var groups = LabelLayoutGroups.Build(labels, pools, defaults, Stopwatch.StartNew(), ref checks, TimeSpan.FromSeconds(5));
            Assert.NotNull(groups);
            Assert.Equal(labels.Length, groups.Sum(group => group.Count));
            for (int i = 0; i < labels.Length; i++)
            {
                for (int j = 0; j < labels.Length; j++)
                {
                    Assert.Equal(reachable[i, j], groups.Any(group => group.Contains(i) && group.Contains(j)));
                }
            }
        }
    }

    [Theory]
    [InlineData(100, 1)]
    [InlineData(100, 10)]
    [InlineData(500, 10)]
    public void GroupingLargePoolsKeepsIndependentComponents(int count, int clusterSize)
    {
        var labels = new LayoutLabel[count];
        var pools = new IReadOnlyList<LabelCandidate>[count];
        var defaults = new LabelCandidate[count];
        var range = new LabelSearchRange("Measurement", 7, 7, 7, 96);
        for (int i = 0; i < count; i++)
        {
            labels[i] = Label(i, (i / clusterSize) * 200, (i % clusterSize) * 0.1, false);
            defaults[i] = LabelCandidates.Default(labels[i]);
            pools[i] = LabelCandidates.Build(labels[i], new LabelRole(LabelKind.TerminalShort, AlongEscape.Both), range: range);
        }

        for (int run = 0; run < 3; run++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long checks = 0;
            var timer = Stopwatch.StartNew();
            var groups = LabelLayoutGroups.Build(labels, pools, defaults, timer, ref checks, TimeSpan.FromSeconds(30));
            timer.Stop();
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Assert.NotNull(groups);
            Assert.Equal(count / clusterSize, groups.Count);
            Assert.All(groups, group => Assert.Equal(clusterSize, group.Count));
            output.WriteLine($"labels={count}, cluster={clusterSize}, run={run}: {timer.Elapsed.TotalMilliseconds:F2} ms, {allocated} bytes, {checks} checks");
        }
    }

    [Fact]
    public void DisjointCandidateBoxesDoNotConsumeConflictBudget()
    {
        LayoutLabel first = Label(0, 0, 0, false);
        LayoutLabel second = Label(1, 0, 10, false);
        LabelCandidate[] defaults = [LabelCandidates.Default(first), LabelCandidates.Default(second)];
        var firstFar = new LabelPoint(10, 10);
        var secondFar = new LabelPoint(10, 0);
        IReadOnlyList<LabelCandidate>[] pools =
        [
            [defaults[0], LabelCandidates.Default(first with { Origin = firstFar, DefaultPosition = firstFar })],
            [defaults[1], LabelCandidates.Default(second with { Origin = secondFar, DefaultPosition = secondFar })]
        ];
        long checks = LabelLayoutConfig.MaxPreparationChecks - 1;
        var groups = LabelLayoutGroups.Build([first, second], pools, defaults, Stopwatch.StartNew(), ref checks, TimeSpan.FromSeconds(5));
        Assert.NotNull(groups);
        Assert.Equal(2, groups.Count);
        Assert.Equal(LabelLayoutConfig.MaxPreparationChecks - 1, checks);
    }
    private static LayoutLabel Label(int id, double x, double y, bool vertical)
    {
        var origin = new LabelPoint(x, y);
        var along = vertical ? new LabelPoint(0, 1) : new LabelPoint(1, 0);
        var normal = vertical ? new LabelPoint(-1, 0) : new LabelPoint(0, 1);
        return new LayoutLabel(id, id, 0, 0.7, origin, origin, along, normal, 3, 1);
    }
}

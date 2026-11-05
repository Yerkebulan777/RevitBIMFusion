using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelConstraintRepairTests
{
    [Fact]
    public void ConstrainedLabelKeepsItsOnlyPlaceBeforeFlexibleLabel()
    {
        LayoutLabel[] labels = [Label(0, 0), Label(1, 0)];
        IReadOnlyList<LabelQuad>[] obstacles = [[], OnlyAllow(labels[1], 0)];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        Assert.Equal(0, result.Traces![1].Rank);
        Assert.Equal(0, result.Placements[1]!.Position.X, 8);
        AssertClear(result, obstacles);
    }

    [Fact]
    public void CountsAreUpdatedAfterEachPlacement()
    {
        LayoutLabel[] labels = [Label(0, 0), Label(2, 0), Label(1, 1)];
        IReadOnlyList<LabelQuad>[] obstacles =
        [OnlyAllow(labels[0], 0), OnlyAllow(labels[1], 0, 0.325), OnlyAllow(labels[2], 1, 1.325)];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        Assert.Equal(0, result.Traces![0].Rank);
        Assert.Equal(1, result.Traces[1].Rank);
        Assert.Equal(2, result.Traces[2].Rank);
        AssertClear(result, obstacles);
    }

    [Fact]
    public void OneBlockerMovesToItsOtherFreePlace()
    {
        LayoutLabel[] labels = [Label(0, 0), Label(1, -0.325), Label(2, 0)];
        IReadOnlyList<LabelQuad>[] obstacles =
        [OnlyAllow(labels[0], 0, 0.325), OnlyAllow(labels[1], -0.325, 0), OnlyAllow(labels[2], 0, -0.325)];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        Assert.Equal(0.325, result.Placements[0]!.Position.X, 8);
        Assert.Equal(-0.325, result.Placements[1]!.Position.X, 8);
        Assert.Equal(0, result.Placements[2]!.Position.X, 8);
        Assert.Equal(2, result.Traces![0].SwappedWith);
        Assert.Equal(0, result.Traces[2].SwappedWith);
        AssertClear(result, obstacles);
    }

    [Fact]
    public void BlockedFitAsksNeighborTextToMoveBeforeLeavingItsLine()
    {
        // Подпись 0 ставится первой; раньше подпись 1 сразу ушла бы в свободный ряд, не трогая соседа.
        LayoutLabel[] labels = [Label(0, 0), Label(1, 0)];
        LabelPoint row = LabelCandidates.BuildCandidates(labels[1], new LabelRole(LabelKind.Fit, AlongDirection.None))
            .First(static candidate => candidate.Row == 1).Position;
        IReadOnlyList<LabelQuad>[] obstacles = [OnlyAllow(labels[0], 0, 0.325), OnlyAllowPoints(labels[1], new LabelPoint(0, 0), row)];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        Assert.Equal(0, result.UnresolvedCount);
        LabelLayoutTestKit.AssertClear(result);
        Assert.Equal(0.325, result.Placements[0]!.Position.X, 8);
        Assert.Equal(0, result.Placements[1]!.Position.X, 8);
        Assert.Equal(0, result.Placements[1]!.Row);
        Assert.False(result.Traces![1].LineFirst);
        Assert.Equal(0, result.Traces[1].SwappedWith);
        Assert.Equal(1, result.Traces[0].Probes);
        Assert.Equal(2, result.Traces[1].Probes);
        Assert.True(result.Traces[0].LineFirst);
    }

    [Fact]
    public void RepairCountsProbesOnBothCollidingTextsOnly()
    {
        LayoutLabel[] labels = [Label(0, 0), Label(1, -0.325), Label(2, 0)];
        IReadOnlyList<LabelQuad>[] obstacles =
        [OnlyAllow(labels[0], 0, 0.325), OnlyAllow(labels[1], -0.325, 0), OnlyAllow(labels[2], 0, -0.325)];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        Assert.Equal(2, result.Traces![0].SwappedWith);
        Assert.Equal(1, result.Traces[0].Probes);
        Assert.Equal(0, result.Traces[1].Probes);
        Assert.Equal(3, result.Traces[2].Probes);
        Assert.True(result.Traces[0].LineFirst);
        Assert.Equal(0, LabelLayoutTestKit.Run([Label(5, 0)]).Traces![0].Probes);
    }

    [Fact]
    public void RepairIsDeterministicWhenInputOrderIsReversed()
    {
        LayoutLabel[] labels = [Label(0, 0), Label(1, -0.325), Label(2, 0)];
        IReadOnlyList<LabelQuad>[] obstacles =
        [OnlyAllow(labels[0], 0, 0.325), OnlyAllow(labels[1], -0.325, 0), OnlyAllow(labels[2], 0, -0.325)];
        LabelLayoutResult forward = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        LabelLayoutResult reverse = LabelBatchLayout.ArrangeLabels([.. Enumerable.Reverse(labels)], [.. Enumerable.Reverse(obstacles)]);
        Assert.Equal(LabelLayoutTestKit.Keys(forward), LabelLayoutTestKit.Keys(reverse));
        Assert.Equal(0.325, reverse.Placements[2]!.Position.X, 8);
        AssertClear(reverse, [.. Enumerable.Reverse(obstacles)]);
    }

    [Fact]
    public void FailedRepairLeavesEarlierPlacementsAndTracesUntouched()
    {
        LayoutLabel[] labels = [Label(0, 0), Label(1, 0)];
        IReadOnlyList<LabelQuad>[] obstacles = [OnlyAllow(labels[0], 0), OnlyAllow(labels[1], 0)];
        LabelLayoutResult alone = LabelBatchLayout.ArrangeLabels([labels[0]], [obstacles[0]]);
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        Assert.Equal(alone.Placements[0], result.Placements[0]);
        Assert.Equal(-1, result.Traces![0].SwappedWith);
        Assert.Equal(alone.Traces![0].ByObstacle, result.Traces[0].ByObstacle);
        Assert.Equal(alone.Traces[0].ByPlaced, result.Traces[0].ByPlaced);
        Assert.Equal(alone.Traces[0].Rejected, result.Traces[0].Rejected);
    }

    [Fact]
    public void RepairDoesNotMoveASecondBlocker()
    {
        LayoutLabel[] labels =
        [Label(0, 0), Label(1, 0) with { Origin = new LabelPoint(-0.325, 0) },
            Label(2, -0.325) with { Origin = new LabelPoint(-0.65, 0) }, Label(3, -0.325)];
        IReadOnlyList<LabelQuad>[] obstacles =
        [OnlyAllow(labels[0], 0, 0.325), OnlyAllow(labels[1], 0, -0.325),
            OnlyAllow(labels[2], -0.325, -0.65), OnlyAllow(labels[3], -0.325, -0.65)];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        Assert.Equal(0, result.Placements[0]!.Position.X, 8);
        Assert.Equal(-0.325, result.Placements[1]!.Position.X, 8);
        Assert.Equal(-0.65, result.Placements[2]!.Position.X, 8);
        Assert.All(result.Traces!, trace => Assert.Equal(-1, trace.SwappedWith));
    }

    [Fact]
    public void RepairRejectsAnAlternativeWhoseLeaderCrossesPlacedLeader()
    {
        LayoutLabel crossing = Label(3, 0.15) with
        {
            DefaultPosition = new LabelPoint(0.15, -0.2), Origin = new LabelPoint(0.15, -0.2),
            Along = new LabelPoint(0, 1), Normal = new LabelPoint(-1, 0),
        };
        LayoutLabel[] labels = [Label(0, 0), Label(1, -0.325), Label(2, 0), crossing];
        IReadOnlyList<LabelQuad>[] obstacles =
        [OnlyAllow(labels[0], 0, 0.325), OnlyAllow(labels[1], -0.325, 0),
            OnlyAllow(labels[2], 0, -0.325), OnlyAllowPoints(crossing, new LabelPoint(0.15, 0.125))];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        LabelCandidate alternative = LabelCandidates.BuildCandidates(labels[0], new LabelRole(LabelKind.Fit, AlongDirection.None))
            .Single(candidate => candidate.Row == 0 && Math.Abs(candidate.Position.X - 0.325) < 1e-8);
        Assert.False(alternative.Frame.Intersects(result.Placements[3]!.Frame));
        Assert.True(LabelGeometry.Conflicts(alternative, result.Placements[3]!));
        Assert.Equal(0, result.Placements[0]!.Position.X, 8);
        Assert.All(result.Traces!, trace => Assert.Equal(-1, trace.SwappedWith));
    }

    private static LayoutLabel Label(int id, double x) =>
        new(id, id, 0, 1, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 0.04, 0.1, ChainKey: $"repair{id}");

    private static LabelQuad[] OnlyAllow(LayoutLabel label, params double[] x) =>
        OnlyAllowPoints(label, [.. x.Select(value => new LabelPoint(value, 0))]);

    private static LabelQuad[] OnlyAllowPoints(LayoutLabel label, params LabelPoint[] positions)
    {
        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.BuildCandidates(label, new LabelRole(LabelKind.Fit, AlongDirection.None));
        LabelQuad[] walls = [.. candidates.Where(candidate => !positions.Any(position => (candidate.Position - position).Length < 1e-8)).Select(candidate => candidate.Frame)];
        Assert.Equal(positions.Length, candidates.Count(candidate => !walls.Any(wall => wall.Intersects(candidate.Frame))));
        return walls;
    }

    private static void AssertClear(LabelLayoutResult result, IReadOnlyList<LabelQuad>[] obstacles)
    {
        Assert.Equal(0, result.UnresolvedCount);
        LabelLayoutTestKit.AssertClear(result);
        for (int i = 0; i < obstacles.Length; i++)
        {
            Assert.DoesNotContain(obstacles[i], wall => wall.Intersects(result.Placements[i]!.Frame));
        }
    }
}

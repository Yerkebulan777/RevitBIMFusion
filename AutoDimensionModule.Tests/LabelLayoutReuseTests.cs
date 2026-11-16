using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelLayoutReuseTests
{
    [Fact]
    public void SameInputsReusePositionsWithActualTextKeys()
    {
        LayoutLabel[] planned = [Label("plan", 0), Label("plan", 1)];
        LayoutLabel[] actual = [Label("actual", 0), Label("actual", 1)];
        IReadOnlyList<LabelQuad>[] obstacles = [[], []];
        LabelLayoutResult solved = LabelBatchLayout.ArrangeLabels(planned, obstacles);

        LabelLayoutResult? reused = LabelLayoutReuse.TryReuse(planned, obstacles, solved, actual, obstacles);

        Assert.NotNull(reused);
        Assert.Equal(solved.Placements.Select(p => p?.Position), reused.Placements.Select(p => p?.Position));
        Assert.Equal(actual.Select(LabelCandidates.BuildTextKey), reused.Plans.SelectMany(p => p.TextKeys));
    }

    [Fact]
    public void ChangedGeometryOrObstacleRejectsReuse()
    {
        LayoutLabel[] planned = [Label("plan", 0)];
        IReadOnlyList<LabelQuad>[] obstacles = [[]];
        LabelLayoutResult solved = LabelBatchLayout.ArrangeLabels(planned, obstacles);
        LayoutLabel[] moved = [planned[0] with { DefaultPosition = new LabelPoint(1, 0.00000000001) }];
        IReadOnlyList<LabelQuad>[] changed = [[LabelQuad.FromBox(new XyBox(0, 0, 1, 1))]];

        Assert.Null(LabelLayoutReuse.TryReuse(planned, obstacles, solved, moved, obstacles));
        Assert.Null(LabelLayoutReuse.TryReuse(planned, obstacles, solved, planned, changed));
    }

    [Fact]
    public void TruncationRejectsReuse()
    {
        LayoutLabel[] planned = [Label("plan", 0)];
        LayoutLabel[] actual = [planned[0] with { ChainKey = "actual" }];
        IReadOnlyList<LabelQuad>[] obstacles = [[]];
        LabelLayoutResult solved = LabelBatchLayout.ArrangeLabels(planned, obstacles);

        Assert.NotNull(LabelLayoutReuse.TryReuse(planned, obstacles, solved, actual, obstacles));
        Assert.Null(LabelLayoutReuse.TryReuse(planned, obstacles, solved with { Truncated = true }, actual, obstacles));
    }
    [Fact]
    public void ReusesAndRebasesRealisticFloatingPointDifferences()
    {
        LayoutLabel[] planned = [Label("plan", 0)];
        LabelPoint delta = new(1.5e-12, -4e-13);
        LayoutLabel[] actual = [planned[0] with { ChainKey = "actual", Origin = planned[0].Origin + delta, DefaultPosition = planned[0].DefaultPosition + delta, Length = planned[0].Length + 1e-14 }];
        IReadOnlyList<LabelQuad>[] obstacles = [[]];
        LabelLayoutResult solved = LabelBatchLayout.ArrangeLabels(planned, obstacles);

        LabelLayoutResult? reused = LabelLayoutReuse.TryReuse(planned, obstacles, solved, actual, obstacles);

        Assert.NotNull(reused);
        Assert.Equal(solved.Placements[0]!.Position + delta, reused.Placements[0]!.Position);
        Assert.Equal(actual[0].Origin, reused.Placements[0]!.Origin);
        LabelLayoutResult independent = LabelBatchLayout.ArrangeLabels(actual, obstacles);
        Assert.Equal(independent.UnresolvedCount, reused.UnresolvedCount);
        Assert.InRange((independent.Placements[0]!.Position - reused.Placements[0]!.Position).Length, 0, 1e-9);
    }
    [Fact]
    public void TinyChangeThatCreatesObstacleConflictFallsBack()
    {
        LayoutLabel[] planned = [Label("plan", 0)];
        const double delta = 5e-10;
        LabelCandidate original = LabelCandidates.CreateDefaultCandidate(planned[0]);
        var obstacle = new LabelQuad(new LabelPoint(original.Frame.Center.X + original.Frame.HalfWidth + 0.4 - LabelLayoutConfig.GeometryTolerance + delta / 2, original.Frame.Center.Y), new LabelPoint(1, 0), 0.4, 0.4);
        IReadOnlyList<LabelQuad>[] obstacles = [[obstacle]];
        LabelLayoutResult solved = LabelBatchLayout.ArrangeLabels(planned, obstacles);
        LayoutLabel[] actual = [planned[0] with { Origin = planned[0].Origin + new LabelPoint(delta, 0), DefaultPosition = planned[0].DefaultPosition + new LabelPoint(delta, 0) }];

        Assert.False(original.Frame.Intersects(obstacle));
        Assert.True(LabelCandidates.CreateDefaultCandidate(actual[0]).Frame.Intersects(obstacle));
        Assert.Null(LabelLayoutReuse.TryReuse(planned, obstacles, solved, actual, obstacles));
    }

    [Fact]
    public void TinyChangeAcrossClassificationBoundaryFallsBack()
    {
        LayoutLabel label = Label("plan", 0);
        LayoutLabel[] planned = [label with { Length = label.Width - 1e-10 }];
        LayoutLabel[] actual = [label with { Length = label.Width + 1e-10 }];
        IReadOnlyList<LabelQuad>[] obstacles = [[]];
        LabelLayoutResult solved = LabelBatchLayout.ArrangeLabels(planned, obstacles);

        Assert.Null(LabelLayoutReuse.TryReuse(planned, obstacles, solved, actual, obstacles));
    }

    [Fact]
    public void NeighborGapCheckRejectsTextPassingItsNeighbor()
    {
        LayoutLabel[] labels = [Label("a", 0), Label("a", 1)];
        LabelRole[] roles = [new LabelRole(LabelKind.ChainEndShort, AlongDirection.Positive) { PositiveLineNeighborIndex = 1, LineDirections = AlongDirection.Positive }, new LabelRole(LabelKind.FitMedium, AlongDirection.None)];
        LabelCandidate a = LabelCandidates.CreateDefaultCandidate(labels[0]);
        LabelCandidate b = LabelCandidates.CreateDefaultCandidate(labels[1]);
        LabelCandidate?[] placed = [a, b];
        Assert.True(LabelBatchLayout.HasNeighborGap(labels, roles, placed, 0, a));
        LabelCandidate crossing = LabelForecast.WithActualPosition(a, new LabelPoint(b.Frame.Center.X + 1, a.Position.Y));
        Assert.False(LabelBatchLayout.HasNeighborGap(labels, roles, placed, 0, crossing));
    }
    [Fact]
    public void FitAlongCheckHonorsSegmentEndMargin()
    {
        LayoutLabel label = Label("a", 0);
        double max = (label.Length - label.Width) / 2 - LabelLayoutConfig.CalculateFitSegmentEndGap(1);
        Assert.True(LabelCandidates.FitsAlongSegment(label, max));
        Assert.False(LabelCandidates.FitsAlongSegment(label, max + 2 * LabelLayoutConfig.GeometryTolerance));
    }
    private static LayoutLabel Label(string key, int sequence)
    {
        var p = new LabelPoint(sequence * 2, 0);
        return new LayoutLabel(sequence, 0, sequence, 2, p, p, new LabelPoint(1, 0), new LabelPoint(0, 1), 0.4, 0.15, ChainKey: key, CharCount: 3);
    }
}



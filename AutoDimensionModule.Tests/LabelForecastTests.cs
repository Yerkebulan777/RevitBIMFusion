using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelForecastTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ForecastUsesGlobalSolutionWithObstaclesAndAdaptedFrames(bool rotated)
    {
        LabelPoint along = rotated ? new(0, 1) : new(1, 0);
        LabelPoint normal = along.Perp;
        LayoutLabel Label(int id) => new(id, id, 0, 10, default, default, along, normal, 4 + id, 1.3, 0.3, "chain" + id, 4)
        {
            GlyphLift = 0.3,
        };
        LayoutLabel[] labels = [Label(0), Label(1)];
        LabelQuad wall = new(default, along, 20, 0.6);
        LabelLayoutResult solved = LabelBatchLayout.ArrangeLabels(labels, [[wall], [wall]]);
        LabelCandidate[] snapshots = [.. labels.Select(LabelCandidates.CreateDefaultCandidate)];

        LabelQuad[] forecast = LabelForecast.BuildCandidates(solved.Plans, snapshots).Select(static candidate => candidate.Frame).ToArray();

        Assert.Equal(0, solved.UnresolvedCount);
        Assert.Contains(solved.Placements, chosen => chosen is { HasLeader: true, Row: > 0 });
        Assert.Equal(solved.Placements.Select(chosen => chosen!.Frame), forecast);
        Assert.False(forecast[0].Intersects(forecast[1]));
        Assert.All(forecast, frame => Assert.False(frame.Intersects(wall)));
        Assert.All(snapshots, snapshot => Assert.Equal(default, snapshot.Position));
    }

    [Fact]
    public void IncompleteComponentKeepsAllSnapshotsWhileIndependentComponentMoves()
    {
        LabelCandidate first = Candidate("a", 0), second = Candidate("b", 10), independent = Candidate("c", 20);
        LabelCandidate movedFirst = Candidate("a", 2), movedIndependent = Candidate("c", 22);
        LabelComponentPlan[] plans = [new(["a", "b"], [movedFirst, null]), new(["c"], [movedIndependent])];

        LabelQuad[] forecast = LabelForecast.BuildCandidates(plans, [first, second, independent]).Select(static candidate => candidate.Frame).ToArray();

        Assert.Equal(new[] { first.Frame, second.Frame, movedIndependent.Frame }, forecast);
    }

    [Theory]
    [InlineData(true, 0.5)]
    [InlineData(false, 2)]
    public void SlotWithoutAWriteKeepsSnapshot(bool leader, double toleranceMultiple)
    {
        LabelCandidate snapshot = Candidate("a", 0);
        LabelCandidate chosen = Candidate("a", LabelLayoutConfig.ApplyTolerance * toleranceMultiple) with { HasLeader = leader };

        LabelQuad[] forecast = LabelForecast.BuildCandidates([new(["a"], [chosen])], [snapshot]).Select(static candidate => candidate.Frame).ToArray();

        Assert.Equal(snapshot.Frame, Assert.Single(forecast));
    }

    [Fact]
    public void ForecastUsesStableKeysAndKeepsSnapshotOrder()
    {
        LabelCandidate first = Candidate("a", 0), second = Candidate("b", 10);
        LabelCandidate movedFirst = Candidate("a", 2), movedSecond = Candidate("b", 12);

        LabelQuad[] forecast = LabelForecast.BuildCandidates([new(["b", "a"], [movedSecond, movedFirst])], [first, second]).Select(static candidate => candidate.Frame).ToArray();

        Assert.Equal(new[] { movedFirst.Frame, movedSecond.Frame }, forecast);
        Assert.Equal(new LabelPoint(0, 0), first.Position);
        Assert.Equal(new LabelPoint(10, 0), second.Position);
    }

    [Fact]
    public void MissingSnapshotKeepsComponentStationaryAndDoesNotBlockTheNextOne()
    {
        LabelCandidate first = Candidate("a", 0), second = Candidate("b", 10);
        LabelCandidate movedSecond = Candidate("b", 12);
        LabelComponentPlan[] plans =
        [
            new(["a", "missing"], [Candidate("a", 2), Candidate("missing", 5)]),
            new(["b"], [movedSecond]),
        ];

        LabelQuad[] forecast = LabelForecast.BuildCandidates(plans, [first, second]).Select(static candidate => candidate.Frame).ToArray();

        Assert.Equal(new[] { first.Frame, movedSecond.Frame }, forecast);
        Assert.Empty(LabelForecast.BuildCandidates([], []));
    }

    private static LabelCandidate Candidate(string key, double x) =>
        new(new(x, 0), new(new(x, 0), new(1, 0), 1.5, 0.5), default, default, default, true, 0, 1, TextKey: key);
}

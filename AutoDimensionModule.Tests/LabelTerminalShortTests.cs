using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelTerminalShortTests
{
    [Fact]
    public void TerminalStepIsAtLeastHalfProxyPlusGap()
    {
        LayoutLabel label = Short(0, x: 0, terminalGap: 0.5);
        Assert.Equal(2, LabelCandidates.TerminalStep(label), 9);
        Assert.True(LabelCandidates.TerminalStep(label) >= (label.Width / 2) + label.TerminalGap);
    }

    [Fact]
    public void PhaseAUsesFixedAlongStepsOnStaffRow()
    {
        LayoutLabel label = Short(0, x: 0, terminalGap: 0.5);
        List<LabelCandidate> phaseA = PhaseA(Build(label));
        Assert.Equal(LabelLayoutConfig.TerminalPhaseASteps * 2, phaseA.Count);
        Assert.Equal([-2.0, 2.0, -4.0, 4.0, -6.0, 6.0, -8.0, 8.0, -10.0, 10.0], phaseA.Select(candidate => candidate.AlongShift));
        Assert.All(phaseA, candidate =>
        {
            Assert.Equal(0, candidate.Phase);
            Assert.Equal(0, candidate.Row);
            Assert.Equal(0, candidate.Offset, 8);
            Assert.True(candidate.HasLeader);
            Assert.Equal(label.Width, (candidate.End - candidate.Elbow).Length, 8);
        });
    }

    [Fact]
    public void FirstFivePhaseAStepsAreInFullPool()
    {
        LayoutLabel label = Short(0, x: 0);
        int[] steps = [.. PhaseA(Build(label)).Where(candidate => candidate.AlongShift > 0).Select(candidate => candidate.Step)];
        Assert.Equal([1, 2, 3, 4, 5], steps);
    }

    [Fact]
    public void ShortGroupEndsAreMirroredAndSkipInwardEscape()
    {
        LayoutLabel[] labels = [Short(0, x: 0, sequence: 0), Short(1, x: 0.7, sequence: 1)];
        LabelRole[] roles = LabelClassifier.Classify(labels);
        List<LabelCandidate> startA = PhaseA(LabelCandidates.Build(labels[0], roles[0]));
        List<LabelCandidate> endA = PhaseA(LabelCandidates.Build(labels[1], roles[1]));
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Negative), roles[0]);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive), roles[1]);
        Assert.Equal(LabelLayoutConfig.TerminalPhaseASteps, startA.Count);
        Assert.Equal(LabelLayoutConfig.TerminalPhaseASteps, endA.Count);
        Assert.All(startA, candidate => Assert.True(candidate.AlongShift < 0));
        Assert.All(endA, candidate => Assert.True(candidate.AlongShift > 0));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void ReversedChainSendsFirstGeometricShortToNegativeAlong(double alongX, double alongY)
    {
        var along = new LabelPoint(alongX, alongY);
        var normal = new LabelPoint(-along.Y, along.X);
        LabelPoint[] reversed =
        [
            along * 0.7,
            along * 0
        ];
        int[] order = LabelChainKeys.OrderByAlong(reversed, along);
        var labels = new LayoutLabel[reversed.Length];
        for (int sequence = 0; sequence < order.Length; sequence++)
        {
            int index = order[sequence];
            LabelPoint center = reversed[index];
            labels[index] = new LayoutLabel(index, 0, sequence, 0.7, center, center, along, normal, 3, 1);
        }

        LabelRole[] roles = LabelClassifier.Classify(labels);
        int first = order[0];
        int last = order[^1];
        Assert.True(reversed[first].Dot(along) < reversed[last].Dot(along));
        Assert.Equal(0, labels[first].Sequence);
        Assert.Equal(1, labels[last].Sequence);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Negative), roles[first]);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive), roles[last]);
        Assert.All(PhaseA(LabelCandidates.Build(labels[first], roles[first])), candidate => Assert.True(candidate.AlongShift < 0));
        Assert.All(PhaseA(LabelCandidates.Build(labels[last], roles[last])), candidate => Assert.True(candidate.AlongShift > 0));
    }

    [Fact]
    public void PhaseBKeepsNonZeroOutwardAlongShift()
    {
        LayoutLabel start = Short(0, x: 0, sequence: 0);
        LayoutLabel end = Short(1, x: 0.7, sequence: 1);
        LabelRole[] roles = LabelClassifier.Classify([start, end]);
        List<LabelCandidate> startB = PhaseB(LabelCandidates.Build(start, roles[0]));
        List<LabelCandidate> endB = PhaseB(LabelCandidates.Build(end, roles[1]));
        Assert.NotEmpty(startB);
        Assert.NotEmpty(endB);
        Assert.All(startB, candidate =>
        {
            Assert.NotEqual(0, candidate.Step);
            Assert.True(candidate.AlongShift < 0);
            Assert.True(candidate.Row >= 1);
        });
        Assert.All(endB, candidate =>
        {
            Assert.NotEqual(0, candidate.Step);
            Assert.True(candidate.AlongShift > 0);
            Assert.True(candidate.Row >= 1);
        });
    }

    [Fact]
    public void IsolatedShortPhaseBKeepsBothAlongDirectionsWithoutZeroShift()
    {
        List<LabelCandidate> phaseB = PhaseB(Build(Short(0, x: 0)));
        Assert.Contains(phaseB, candidate => candidate.AlongShift < 0);
        Assert.Contains(phaseB, candidate => candidate.AlongShift > 0);
        Assert.DoesNotContain(phaseB, candidate => candidate.AlongShift == 0 || candidate.Step == 0);
    }

    [Fact]
    public void IsolatedShortKeepsBothAlongDirections()
    {
        List<LabelCandidate> phaseA = PhaseA(Build(Short(0, x: 0)));
        Assert.Contains(phaseA, candidate => candidate.AlongShift < 0);
        Assert.Contains(phaseA, candidate => candidate.AlongShift > 0);
    }

    [Fact]
    public void SmallerFreeStepIsPreferredWhenSeniorGoalsTie()
    {
        LayoutLabel[] labels = [Short(0, x: 0, sequence: 0), Short(1, x: 0.7, sequence: 1)];
        LabelLayoutResult result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[0]!.Phase);
        Assert.Equal(0, result.Placements[1]!.Phase);
        Assert.Equal(1, result.Placements[0]!.Step);
        Assert.Equal(1, result.Placements[1]!.Step);
        Assert.True(result.Placements[0]!.AlongShift < 0);
        Assert.True(result.Placements[1]!.AlongShift > 0);
    }

    [Fact]
    public void JointlyFreePhaseAIsNotOccupiedByRejectedNeighbor()
    {
        LayoutLabel[] labels =
        [
            Fit(0, x: -20, sequence: 0),
            Short(1, x: 0, sequence: 1),
            Short(2, x: 0.7, sequence: 2),
            Fit(3, x: 20, sequence: 3)
        ];
        LabelLayoutResult result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.False(result.Placements[0]!.HasLeader);
        Assert.False(result.Placements[3]!.HasLeader);
        Assert.Equal(1, result.Placements[1]!.Step);
        Assert.Equal(1, result.Placements[2]!.Step);
        Assert.Equal(0, result.Placements[1]!.Phase);
        Assert.Equal(0, result.Placements[2]!.Phase);
        Assert.True(result.Placements[1]!.AlongShift < 0);
        Assert.True(result.Placements[2]!.AlongShift > 0);
    }

    [Fact]
    public void RecoveryExtendsTerminalAlongWhenStandardStepsAreBlocked()
    {
        LayoutLabel label = Short(0, x: 0, terminalGap: 2);
        double step = LabelCandidates.TerminalStep(label);
        var blocked = new List<LabelBox>();
        for (int k = 1; k <= LabelLayoutConfig.TerminalPhaseASteps; k++)
        {
            double along = k * step;
            blocked.Add(new LabelBox(-along - 1.4, -4.6, -along + 1.4, 4.6));
            blocked.Add(new LabelBox(along - 1.4, -4.6, along + 1.4, 4.6));
        }

        LabelLayoutResult result = LabelBatchLayout.Run([label], [blocked], TimeSpan.FromMilliseconds(500));
        Assert.Equal(0, result.UnresolvedCount);
        Assert.NotNull(result.Placements[0]);
        Assert.True(
            result.Placements[0]!.Step > LabelLayoutConfig.TerminalPhaseASteps
            || result.Placements[0]!.Row > LabelLayoutConfig.PreferredRows,
            result.Placements[0]!.CandidateKey);
        Assert.True(Math.Abs(result.Placements[0]!.AlongShift) > 0);
    }

    [Fact]
    public void BlockedPhaseAUsesPhaseBInsteadOfSkipping()
    {
        LayoutLabel label = Short(0, x: 0, terminalGap: 0.5);
        double step = LabelCandidates.TerminalStep(label);
        var blocked = new List<LabelBox>();
        for (int k = 1; k <= LabelLayoutConfig.TerminalPhaseASteps; k++)
        {
            blocked.Add(new LabelBox((-k * step) - 1.6, -0.05, (-k * step) + 1.6, 0.95));
            blocked.Add(new LabelBox((k * step) - 1.6, -0.05, (k * step) + 1.6, 0.95));
        }

        LabelLayoutResult result = LabelBatchLayout.Run([label], [blocked], TimeSpan.FromMilliseconds(500));
        Assert.Equal(0, result.UnresolvedCount);
        Assert.NotNull(result.Placements[0]);
        Assert.Equal(1, result.Placements[0]!.Phase);
        Assert.True(result.Placements[0]!.Row >= 1);
        Assert.True(result.Placements[0]!.Offset > 0);
        Assert.NotEqual(0, result.Placements[0]!.AlongShift);
        Assert.NotEqual(0, result.Placements[0]!.Step);
    }

    [Fact]
    public void SolverRejectsSwappedAlongOrderWithoutBoxOverlap()
    {
        LabelCandidate earlier = Candidate(sequence: 0, along: 4, y: 0);
        LabelCandidate later = Candidate(sequence: 1, along: 0, y: 10);
        Assert.False(LabelGeometry.Conflicts(earlier, later));
        Assert.True(LabelGeometry.ViolatesChainOrder(earlier, later));
        LabelSolveResult result = LabelGroupSolver.Solve([[earlier], [later]], null, TimeSpan.FromSeconds(1), 10_000);
        Assert.Equal(LabelSolveStatus.UnresolvedCandidateSet, result.Status);
        Assert.Empty(result.Choices);
    }

    private static List<LabelCandidate> PhaseA(IReadOnlyList<LabelCandidate> candidates) => [.. candidates.Where(candidate => candidate.Phase == 0)];

    private static List<LabelCandidate> PhaseB(IReadOnlyList<LabelCandidate> candidates) => [.. candidates.Where(candidate => candidate.Phase != 0)];

    private static IReadOnlyList<LabelCandidate> Build(LayoutLabel label) => LabelCandidates.Build(label, LabelClassifier.Classify([label])[0]);

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels)
    {
        IReadOnlyList<LabelBox> empty = [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(empty, labels.Count).ToArray(), TimeSpan.FromMilliseconds(500));
    }

    private static LayoutLabel Short(int id, double x, int sequence = 0, double terminalGap = 0) =>
        new(id, 0, sequence, 0.7, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, TerminalGap: terminalGap);

    private static LayoutLabel Fit(int id, double x, int sequence = 0) =>
        new(id, 0, sequence, 10, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);

    private static LabelCandidate Candidate(int sequence, double along, double y)
    {
        var position = new LabelPoint(along, y);
        return new LabelCandidate(position, new LabelBox(along - 0.2, y - 0.2, along + 0.2, y + 0.2), position, position, position, false, 0, 0, along, 0, 0, sequence, along);
    }
}

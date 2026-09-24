using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelTerminalShortTests
{
    [Fact]
    public void TerminalStepUsesHalfProxyWidth()
    {
        LayoutLabel label = Short(0, 0);
        var candidates = Build(label);
        LabelCandidate first = Assert.Single(candidates, candidate => candidate.Phase == 0 && candidate.Step == 1 && candidate.AlongShift > 0);
        LabelCandidate second = Assert.Single(candidates, candidate => candidate.Phase == 0 && candidate.Step == 2 && candidate.AlongShift > 0);
        Assert.Equal(label.Width / 2, second.AlongShift - first.AlongShift, 9);
    }

    [Fact]
    public void PhaseAUsesFixedAlongStepsOnStaffRow()
    {
        List<LabelCandidate> phaseA = PhaseA(Build(Short(0, 0)));
        Assert.Equal(LabelLayoutConfig.MaxSearchSteps * 2, phaseA.Count);
        Assert.All(phaseA, candidate =>
        {
            Assert.Equal(0, candidate.Phase);
            Assert.Equal(0, candidate.Row);
            Assert.True(candidate.HasLeader);
        });
    }

    [Fact]
    public void ChainEndsShiftOutwardTowardTheirOwnEdge()
    {
        LayoutLabel[] labels = [Short(0, 0, 0), Short(1, 0.7, 1)];
        LabelRole[] roles = LabelClassifier.Classify(labels);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Negative), roles[0]);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive), roles[1]);
        Assert.All(PhaseA(LabelCandidates.Build(labels[0], roles[0])), candidate => Assert.True(candidate.AlongShift < 0));
        Assert.All(PhaseA(LabelCandidates.Build(labels[1], roles[1])), candidate => Assert.True(candidate.AlongShift > 0));
    }

    [Fact]
    public void ChainEndsStayOnTheDimensionLineWhenFree()
    {
        LabelLayoutResult result = Run([Short(0, 0, 0), Short(1, 0.7, 1)]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[0]!.Phase);
        Assert.Equal(0, result.Placements[0]!.Row);
        Assert.True(result.Placements[0]!.AlongShift < 0);
        Assert.Equal(0, result.Placements[1]!.Phase);
        Assert.Equal(0, result.Placements[1]!.Row);
        Assert.True(result.Placements[1]!.AlongShift > 0);
    }

    [Fact]
    public void ChainEndLeavesTheRoomAlongBeforeRaisingInside()
    {
        LayoutLabel end = Short(1, 0.7, 1) with { StaysInRoom = point => point.X > 0.7 && point.Y > 0.1 };
        LabelLayoutResult result = Run([Short(0, 0, 0), end]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[1]!.Phase);
        Assert.True(result.Placements[1]!.AlongShift > 0);
        Assert.Equal(1, result.Placements[1]!.OutOfRoom);
    }

    [Fact]
    public void IsolatedShortKeepsBothAlongDirections()
    {
        List<LabelCandidate> phaseA = PhaseA(Build(Short(0, 0)));
        Assert.Contains(phaseA, candidate => candidate.AlongShift < 0);
        Assert.Contains(phaseA, candidate => candidate.AlongShift > 0);
    }

    [Fact]
    public void SmallerFreeStepIsPreferred()
    {
        LabelLayoutResult result = Run([Short(0, 0, 0), Short(1, 0.7, 1)]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[1]!.Phase);
        Assert.Equal(1, result.Placements[1]!.Step);
        Assert.True(result.Placements[1]!.AlongShift > 0);
    }

    [Fact]
    public void BlockedPhaseAUsesPhaseB()
    {
        LayoutLabel label = Short(0, 0);
        LabelBox staff = LabelCandidates.Default(label).Box;
        double midX = (staff.MinX + staff.MaxX) * 0.5;
        double midY = (staff.MinY + staff.MaxY) * 0.5;
        // WHY: маленькая дыра в штатной рамке, чтобы короткий не закрепился, но лидеры Phase B не пересекли препятствие.
        var blocked = new List<LabelBox>
        {
            new(midX - 0.1, midY - 0.1, midX + 0.1, midY + 0.1),
        };
        foreach (LabelCandidate phaseA in PhaseA(Build(label)))
        {
            LabelBox box = phaseA.Box;
            blocked.Add(new LabelBox(box.MinX + 0.2, box.MinY + 0.2, box.MaxX - 0.2, box.MaxY - 0.2));
        }

        LabelLayoutResult result = LabelBatchLayout.Run([label], [blocked]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(1, result.Placements[0]!.Phase);
        Assert.True(result.Placements[0]!.Row >= 1);
        Assert.True(result.Placements[0]!.HasLeader);
    }

    private static List<LabelCandidate> PhaseA(IReadOnlyList<LabelCandidate> candidates) => [.. candidates.Where(candidate => candidate.Phase == 0)];

    private static IReadOnlyList<LabelCandidate> Build(LayoutLabel label) => LabelCandidates.Build(label, LabelClassifier.Classify([label])[0]);

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels)
    {
        IReadOnlyList<LabelBox> empty = [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(empty, labels.Count).ToArray());
    }

    private static LayoutLabel Short(int id, double x, int sequence = 0) =>
        new(id, 0, sequence, 0.7, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
}

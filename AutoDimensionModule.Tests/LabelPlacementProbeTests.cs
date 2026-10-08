using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelPlacementProbeTests
{
    [Theory]
    [InlineData(3, 1)]
    [InlineData(3, 0.5)]
    [InlineData(3, 2)]
    [InlineData(6, 1)]
    public void EveryMovedCandidateUsesFullWidthThenQuarterWidthPitch(double width, double height)
    {
        var label = Label() with { Width = width, Height = height };
        Assert.Equal(width * LabelLayoutConfig.AlongPitchWidthFactor, label.AlongPitch, 9);
        foreach (LabelKind kind in new[] { LabelKind.RowShort, LabelKind.LineShort })
        {
            IReadOnlyList<LabelCandidate> candidates = LabelCandidates.Build(label, new LabelRole(kind, AlongDirection.Both));
            Assert.All(
                candidates.Where(candidate => candidate.Step > 0),
                candidate => Assert.Equal(
                    LabelLayoutConfig.AlongOffset(candidate.Step, label.Width, label.AlongPitch),
                    Math.Abs(candidate.AlongShift),
                    9));
            Assert.Contains(candidates, candidate => candidate.AlongShift == -label.Width);
            Assert.Contains(candidates, candidate => candidate.AlongShift == label.Width);
        }
    }

    [Fact]
    public void TerminalRaisedCandidatesTryNearRowsBeforeFarRows()
    {
        var candidates = LabelCandidates.Build(Label(), new LabelRole(LabelKind.LineShort, AlongDirection.Positive));
        var near = candidates.First(candidate => candidate.Row == 1 && candidate.Side > 0 && candidate.Step == 1);
        var far = candidates.First(candidate => candidate.Row == 2 && candidate.Side > 0 && candidate.Step == 1);
        Assert.True(LabelCandidates.ComparePreference(near, far) < 0);
    }

    private static LayoutLabel Label() => new(0, 0, 0, 0.7, new LabelPoint(10, 20), new LabelPoint(10, 20), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
}

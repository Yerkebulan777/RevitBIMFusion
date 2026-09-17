using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelPlacementProbeTests
{
    [Fact]
    public void TerminalStartsAtFullWidthAndContinuesByHalfWidth()
    {
        var label = Label();
        var role = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
        var candidates = LabelCandidates.Build(label, role);
        Assert.All(candidates.Where(candidate => candidate.Row == 0), candidate => Assert.Equal(label.Width + (candidate.Step - 1) * label.Width / 2, Math.Abs(candidate.AlongShift), 9));
        Assert.Contains(candidates, candidate => candidate.AlongShift == -label.Width);
        Assert.Contains(candidates, candidate => candidate.AlongShift == label.Width);
    }

    [Fact]
    public void RaisedCandidatesShiftAlongByHalfWidthThenFullWidth()
    {
        var label = Label();
        foreach (LabelKind kind in Enum.GetValues<LabelKind>())
        {
            var candidates = LabelCandidates.Build(label, new LabelRole(kind, AlongEscape.Both));
            LabelCandidate[] raised = [.. candidates.Where(candidate => candidate.Row > 0)];
            Assert.All(raised, candidate => Assert.Equal(candidate.Step * label.Width / 2, Math.Abs(candidate.AlongShift), 9));
            Assert.Contains(raised, candidate => Math.Abs(candidate.AlongShift) == label.Width / 2);
            Assert.Contains(raised, candidate => Math.Abs(candidate.AlongShift) == label.Width);
        }
    }

    [Fact]
    public void TerminalRaisedCandidatesTryNearRowsBeforeFarRows()
    {
        var candidates = LabelCandidates.Build(Label(), new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive));
        var near = candidates.Last(candidate => candidate.Row == 1);
        var far = candidates.First(candidate => candidate.Row == 2);
        Assert.True(LabelCandidates.ComparePreference(near, far) < 0);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    public void ProxyHasHalfMillimeterVerticalMarginsAndOneAndHalfHeightPitch(int scale)
    {
        double glyphHeight = LabelLayoutConfig.SheetMmToModelFt(2.5, scale);
        var metrics = LabelLayoutConfig.CreateMetrics(glyphHeight, scale);
        double margin = LabelLayoutConfig.SheetMmToModelFt(0.5, scale);
        Assert.Equal(margin, metrics.BottomOffset, 9);
        Assert.Equal(glyphHeight + 2 * margin, metrics.ProxyHeight, 9);
        Assert.Equal(1.5 * metrics.ProxyHeight, LabelLayoutConfig.CreateShiftSteps(metrics.ProxyWidth, metrics.ProxyHeight).RowPitch, 9);
    }

#if DEBUG
    [Fact]
    public void DebugKeepsAllRejectedProbesBeforeSuccessfulPlacement()
    {
        var label = Label();
        var role = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
        var staff = LabelCandidates.Build(label, role).Where(candidate => candidate.Phase == 0).ToArray();
        var obstacles = staff.Select(candidate => new LabelBox(candidate.Box.MinX + 0.2, candidate.Box.MinY + 0.2, candidate.Box.MaxX - 0.2, candidate.Box.MaxY - 0.2)).ToArray();
        var result = LabelBatchLayout.Run([label], [obstacles], TimeSpan.FromSeconds(5));
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.DebugRejectedBoxes.Count > 8);
        Assert.All(staff, candidate => Assert.Contains(candidate.Box, result.DebugRejectedBoxes));
        Assert.DoesNotContain(result.Placements[0]!.Box, result.DebugRejectedBoxes);
    }

    [Fact]
    public void DebugKeepsRejectionsFromPlacedTextConflicts()
    {
        var first = Label() with { Length = 10 };
        var second = first with { Id = 1, ChainId = 1 };
        var result = LabelBatchLayout.Run([first, second], [[], []], TimeSpan.FromSeconds(5));
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Contains(LabelCandidates.Default(second).Box, result.DebugRejectedBoxes);
    }

    [Fact]
    public void DebugKeepsEveryProbeWhenAllPositionsAreBlocked()
    {
        var label = Label();
        var role = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
        var candidates = LabelCandidates.Enumerate(label, role, false, LabelSearchRange.All, null).ToArray();
        var result = LabelBatchLayout.Run([label], [[new LabelBox(-1000, -1000, 1000, 1000)]], TimeSpan.FromSeconds(5));
        Assert.Equal(1, result.UnresolvedCount);
        Assert.Equal(candidates.Select(candidate => candidate.Box), result.DebugRejectedBoxes);
    }
#endif
    private static LayoutLabel Label() => new(0, 0, 0, 0.7, new LabelPoint(10, 20), new LabelPoint(10, 20), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
}

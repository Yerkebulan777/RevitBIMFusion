using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelPlacementProbeTests
{
    [Fact]
    public void EveryMovedCandidateUsesFullWidthThenHalfWidthSteps()
    {
        var label = Label();
        foreach (LabelKind kind in new[] { LabelKind.InnerShort, LabelKind.TerminalShort })
        {
            IReadOnlyList<LabelCandidate> candidates = LabelCandidates.Build(label, new LabelRole(kind, AlongEscape.Both));
            Assert.All(
                candidates.Where(candidate => candidate.Step > 0),
                candidate => Assert.Equal(
                    LabelLayoutConfig.AlongOffset(candidate.Step, label.Width, label.AlongStep),
                    Math.Abs(candidate.AlongShift),
                    9));
            Assert.Contains(candidates, candidate => candidate.AlongShift == -label.Width);
            Assert.Contains(candidates, candidate => candidate.AlongShift == label.Width);
        }
    }

    [Fact]
    public void TerminalRaisedCandidatesTryNearRowsBeforeFarRows()
    {
        var candidates = LabelCandidates.Build(Label(), new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive));
        var near = candidates.Last(candidate => candidate.Row == 1 && candidate.Side > 0);
        var far = candidates.First(candidate => candidate.Row == 2 && candidate.Side > 0);
        Assert.True(LabelCandidates.ComparePreference(near, far) < 0);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    public void ProxyStartsAtTextPointAndKeepsOneAndHalfHeightPitch(int scale)
    {
        double glyphHeight = LabelLayoutConfig.SheetMmToModelFt(2.5, scale);
        var metrics = LabelLayoutConfig.CreateMetrics(glyphHeight);
        Assert.Equal(glyphHeight * LabelLayoutConfig.ReferenceHeightFactor, metrics.Height, 9);
        var label = Label() with { Width = metrics.Width, Height = metrics.Height, BottomOffset = metrics.BottomOffset };
        var candidate = LabelCandidates.Default(label);
        Assert.Equal(label.DefaultPosition.Y - metrics.BottomOffset, candidate.Box.MinY, 9);
        var outline = new AutoDimensionModule.Services.TextGlyphMetrics(metrics.Width, metrics.Height, metrics.BottomOffset)
            .CreateProxyOutline(new Autodesk.Revit.DB.XYZ(10, 20, 0), Autodesk.Revit.DB.XYZ.BasisX).ToOutline(0);
        Assert.Equal(20 - metrics.BottomOffset, outline.MinimumPoint.Y, 9);
        LabelShiftSteps shifts = LabelLayoutConfig.CreateShiftSteps(metrics.Width, metrics.Height);
        Assert.Equal(1.5 * metrics.Height, shifts.RowPitch, 9);
        Assert.Equal(shifts.RowPitch, LabelLayoutConfig.PerpOffset(1, shifts.RowPitch), 9);
        Assert.Equal(2 * shifts.RowPitch, LabelLayoutConfig.PerpOffset(2, shifts.RowPitch), 9);
    }

    private static LayoutLabel Label() => new(0, 0, 0, 0.7, new LabelPoint(10, 20), new LabelPoint(10, 20), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
}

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
        foreach (LabelKind kind in new[] { LabelKind.InnerShort, LabelKind.TerminalShort })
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
        var metrics = LabelLayoutConfig.CreateMetrics(glyphHeight, scale);
        double margin = LabelLayoutConfig.SheetMmToModelFt(LabelLayoutConfig.VerticalClearanceSheetMm, scale);
        Assert.Equal(margin, metrics.BottomOffset, 9);
        Assert.Equal(glyphHeight + 2 * margin, metrics.ProxyHeight, 9);
        var label = Label() with { Width = metrics.ProxyWidth, Height = metrics.ProxyHeight, BottomOffset = metrics.BottomOffset };
        var candidate = LabelCandidates.Default(label);
        Assert.Equal(label.DefaultPosition.Y - margin, candidate.Box.MinY, 9);
        var outline = new AutoDimensionModule.Services.TextGlyphMetrics(metrics.ProxyWidth, metrics.ProxyHeight, metrics.BottomOffset)
            .CreateProxyOutline(new Autodesk.Revit.DB.XYZ(10, 20, 0), Autodesk.Revit.DB.XYZ.BasisX).ToOutline(0);
        Assert.Equal(20 - margin, outline.MinimumPoint.Y, 9);
        Assert.Equal(1.5 * metrics.ProxyHeight, LabelLayoutConfig.CreateShiftSteps(metrics.ProxyWidth, metrics.ProxyHeight).RowPitch, 9);
    }

    private static LayoutLabel Label() => new(0, 0, 0, 0.7, new LabelPoint(10, 20), new LabelPoint(10, 20), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
}

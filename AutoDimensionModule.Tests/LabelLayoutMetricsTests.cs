using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelLayoutMetricsTests
{
    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    public void ProxyMatchesRawGlyphWithoutSheetClearance(int viewScale)
    {
        const double paperTextSizeFt = 0.0082021;
        double glyphHeight = paperTextSizeFt * viewScale;
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight);

        Assert.Equal(0.65, LabelLayoutConfig.FontAspectRatio, 9);
        Assert.Equal(3, LabelLayoutConfig.SampleCharCount, 9);
        Assert.Equal(0.3, LabelLayoutConfig.TextLineGapHeightFactor, 9);
        Assert.Equal(glyphHeight, metrics.Height, 9);
        Assert.Equal(glyphHeight * LabelLayoutConfig.FontAspectRatio * LabelLayoutConfig.SampleCharCount, metrics.Width, 9);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0.8)]
    [InlineData(1.2)]
    public void ProxyWidthMultipliesWidthFactor(double widthFactor)
    {
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight: 2, widthFactor);
        Assert.Equal(2 * LabelLayoutConfig.FontAspectRatio * 3 * widthFactor, metrics.Width, 9);
        Assert.Equal(2, metrics.Height, 9);
    }

    [Fact]
    public void ZeroTextDistGapIsSeventyFiveModelMmAtOneToHundredForTwoPointFiveMmText()
    {
        double glyphHeight = LabelLayoutConfig.SheetMmToModelFt(2.5, 100);
        double zeroDist = LabelLayoutConfig.GlyphBottomFromDragPoint(0, glyphHeight);
        double withDist = LabelLayoutConfig.GlyphBottomFromDragPoint(LabelLayoutConfig.SheetMmToModelFt(0.8, 100), glyphHeight);
        Assert.Equal(LabelLayoutConfig.SheetMmToModelFt(75, 1), zeroDist, 9);
        Assert.Equal(zeroDist + LabelLayoutConfig.SheetMmToModelFt(0.8, 100), withDist, 9);
    }

    [Fact]
    public void GlyphBottomAddsThreeTenthsHeightToTextDist()
    {
        Assert.Equal(2.2, LabelLayoutConfig.GlyphBottomFromDragPoint(textDistToLine: 1, glyphHeight: 4), 9);
    }

    [Fact]
    public void ProxySizeIgnoresDisplayText()
    {
        LabelMetrics first = LabelLayoutConfig.CreateMetrics(glyphHeight: 2);
        LabelMetrics second = LabelLayoutConfig.CreateMetrics(glyphHeight: 2);
        Assert.Equal(first, second);
        Assert.Equal(2 * LabelLayoutConfig.FontAspectRatio * 3, first.Width, 9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidGlyphHeightStopsCalculation(double glyphHeight)
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => LabelLayoutConfig.CreateMetrics(glyphHeight));
        Assert.Contains("TEXT_SIZE", error.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidWidthFactorStopsCalculation(double widthFactor)
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => LabelLayoutConfig.CreateMetrics(glyphHeight: 1, widthFactor));
        Assert.Contains("TEXT_WIDTH_SCALE", error.Message);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(-1, 0)]
    [InlineData(0, 1)]
    [InlineData(0, -1)]
    public void ProxyCenterUsesGlyphHeightForBothAxesAndSigns(double alongX, double alongY)
    {
        XYZ textPoint = new(10, 20, 0);
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight: 4);
        var glyphs = new TextGlyphMetrics(metrics.Width, metrics.Height);

        TextOutline outline = glyphs.CreateProxyOutline(textPoint, new XYZ(alongX, alongY, 0));
        Assert.Equal(textPoint, outline.TextPoint);
        Assert.Equal(0, outline.BottomOffset, 9);
        Assert.Equal(metrics.Width, outline.Width, 9);
        Assert.Equal(metrics.Height, outline.Height, 9);
        Assert.Equal(4, outline.GlyphHeight, 9);

        bool horizontal = Math.Abs(alongX) >= Math.Abs(alongY);
        if (horizontal)
        {
            Assert.Equal(10, outline.Center.X, 9);
            Assert.Equal(22, outline.Center.Y, 9);
        }
        else
        {
            Assert.Equal(8, outline.Center.X, 9);
            Assert.Equal(20, outline.Center.Y, 9);
        }
    }

    [Fact]
    public void ProxyBottomSitsOnTextDistPlusThreeTenthsHeight()
    {
        const double glyphHeight = 4;
        const double textDist = 1;
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight);
        var glyphs = new TextGlyphMetrics(metrics.Width, metrics.Height)
        {
            TextOffset = LabelLayoutConfig.GlyphBottomFromDragPoint(textDist, glyphHeight),
        };
        Outline box = glyphs.CreateProxyOutline(new XYZ(10, 20, 0), XYZ.BasisX).ToOutline(0);
        Assert.Equal(22.2, box.MinimumPoint.Y, 9);
        Assert.Equal(26.2, box.MaximumPoint.Y, 9);
    }

    [Fact]
    public void ToOutlineDoesNotInflateClearanceAgain()
    {
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight: 4);
        var glyphs = new TextGlyphMetrics(metrics.Width, metrics.Height);
        Outline box = glyphs.CreateProxyOutline(new XYZ(10, 20, 0), XYZ.BasisX).ToOutline(5);

        Assert.Equal(10 - (metrics.Width / 2), box.MinimumPoint.X, 9);
        Assert.Equal(20, box.MinimumPoint.Y, 9);
        Assert.Equal(10 + (metrics.Width / 2), box.MaximumPoint.X, 9);
        Assert.Equal(24, box.MaximumPoint.Y, 9);
    }

    [Fact]
    public void PreferredSideDoesNotFlipGlyphUp()
    {
        var origin = new LabelPoint(0, 0);
        LayoutLabel plusV = new(0, 0, 0, 10, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, 0.4);
        LayoutLabel minusV = plusV with { Normal = new LabelPoint(0, -1) };

        LabelCandidate plus = LabelCandidates.Default(plusV);
        LabelCandidate minus = LabelCandidates.Default(minusV);

        Assert.Equal(plus.Box, minus.Box);
        Assert.Equal(plus.Position, minus.Position);
        Assert.Equal(-0.4, plus.Box.MinY, 8);
        Assert.Equal(0.6, plus.Box.MaxY, 8);
    }

    [Fact]
    public void RowPitchUsesProxyHeightPlusSheetGap()
    {
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight: 2);
        double rowGap = metrics.Height * (LabelLayoutConfig.RowPitchHeightFactor - 1);
        double pitch = LabelLayoutConfig.RowPitch(metrics.Height, rowGap);
        Assert.Equal(metrics.Height + rowGap, pitch, 9);
        Assert.NotEqual(metrics.Height * 1.8, pitch, 9);

        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), metrics.Width, metrics.Height, RowPitch: pitch);
        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.Build(label, new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive));
        LabelCandidate row1 = Assert.Single(candidates, candidate => candidate.Phase == 1 && candidate.Row == 1 && candidate.Step == 1 && candidate.Side > 0);
        LabelCandidate row2 = Assert.Single(candidates, candidate => candidate.Phase == 1 && candidate.Row == 2 && candidate.Step == 1 && candidate.Side > 0);
        Assert.Equal(metrics.Height, row1.Position.Y, 9);
        Assert.Equal(LabelLayoutConfig.PerpOffset(2, metrics.Height, pitch), row2.Position.Y, 9);
    }

    [Theory]
    [InlineData(3, 0.5)]
    [InlineData(3, 2)]
    [InlineData(6, 1)]
    public void InnerCandidatesStartAtFullWidthThenStepHalf(double width, double height)
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), width, height);
        var role = new LabelRole(LabelKind.InnerShort, AlongEscape.None);
        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.Build(label, role);
        LabelCandidate left = Assert.Single(candidates, candidate => candidate.Side == 1 && candidate.Row == 1 && candidate.Step == 1 && candidate.AlongShift < 0);
        LabelCandidate right = Assert.Single(candidates, candidate => candidate.Side == 1 && candidate.Row == 1 && candidate.Step == 1 && candidate.AlongShift > 0);
        LabelCandidate leftNext = Assert.Single(candidates, candidate => candidate.Side == 1 && candidate.Row == 1 && candidate.Step == 2 && candidate.AlongShift < 0);
        LabelCandidate rightNext = Assert.Single(candidates, candidate => candidate.Side == 1 && candidate.Row == 1 && candidate.Step == 2 && candidate.AlongShift > 0);
        Assert.Equal(-width, left.Position.X, 9);
        Assert.Equal(width, right.Position.X, 9);
        Assert.Equal(-LabelLayoutConfig.AlongOffset(2, width, label.AlongStep), leftNext.Position.X, 9);
        Assert.Equal(LabelLayoutConfig.AlongOffset(2, width, label.AlongStep), rightNext.Position.X, 9);
    }

    [Theory]
    [InlineData(50, 2.5)]
    [InlineData(100, 2.5)]
    [InlineData(100, 5)]
    public void CachedStepsUseHalfWidthAlongAndOneAndHalfHeightAcross(int viewScale, double textSizeMm)
    {
        double glyphHeight = LabelLayoutConfig.SheetMmToModelFt(textSizeMm, viewScale);
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight);
        var glyphs = new TextGlyphMetrics(metrics.Width, metrics.Height);
        LabelShiftSteps shifts = glyphs.ShiftSteps;
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), glyphs.Width, glyphs.Height, glyphs.BottomOffset, RowPitch: shifts.RowPitch, InnerAlongStep: shifts.Along);
        var terminalRole = new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive);
        IReadOnlyList<LabelCandidate> terminals = LabelCandidates.Build(label, terminalRole);
        LabelCandidate staff = Assert.Single(terminals, candidate => candidate.Phase == 0 && candidate.Step == 1);
        LabelCandidate raised = Assert.Single(terminals, candidate => candidate.Row == 1 && candidate.Step == 1 && candidate.Side > 0);
        LabelCandidate raisedNext = Assert.Single(terminals, candidate => candidate.Row == 2 && candidate.Step == 1 && candidate.Side > 0);
        Assert.Equal(glyphs.Width, staff.Position.X, 9);
        Assert.Equal(glyphs.Width, raised.Position.X, 9);
        Assert.Equal(glyphs.Height, raised.Position.Y, 9);
        Assert.Equal(LabelLayoutConfig.PerpOffset(2, glyphs.Height, shifts.RowPitch), raisedNext.Position.Y, 9);

        var innerRole = new LabelRole(LabelKind.InnerShort, AlongEscape.None);
        IReadOnlyList<LabelCandidate> inners = LabelCandidates.Build(label, innerRole);
        LabelCandidate shifted = Assert.Single(inners, candidate => candidate.Side == 1 && candidate.Row == 1 && candidate.Step == 1 && candidate.AlongShift > 0);
        Assert.Equal(glyphs.Width, shifted.Position.X, 9);
    }

    [Fact]
    public void TerminalCandidatesUsePrecomputedStep()
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, InnerAlongStep: 7);
        var role = new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive);
        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.Build(label, role);
        LabelCandidate first = Assert.Single(candidates, candidate => candidate.Phase == 0 && candidate.Step == 1);
        Assert.Equal(label.Width, first.Position.X, 9);
        LabelCandidate second = Assert.Single(candidates, candidate => candidate.Phase == 0 && candidate.Step == 2);
        Assert.Equal(label.Width + 7, second.Position.X, 9);
    }

    [Fact]
    public void InnerAlongStepUsesNamedConfig()
    {
        const double alongStep = 0.123;
        var origin = new LabelPoint(0, 0);
        var inner = new LayoutLabel(1, 0, 1, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, InnerAlongStep: alongStep, RowPitch: 2);
        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.Build(inner, new LabelRole(LabelKind.InnerShort, AlongEscape.None));
        LabelCandidate first = Assert.Single(candidates, candidate => candidate.Side > 0 && candidate.Row == 1 && candidate.Step == 1 && candidate.AlongShift < 0);
        LabelCandidate second = Assert.Single(candidates, candidate => candidate.Side > 0 && candidate.Row == 1 && candidate.Step == 2 && candidate.AlongShift < 0);
        Assert.Equal(-inner.Width, first.AlongShift, 9);
        Assert.Equal(-LabelLayoutConfig.AlongOffset(2, inner.Width, alongStep), second.AlongShift, 9);
        Assert.Equal(inner.Height, first.Position.Y, 9);
    }
}

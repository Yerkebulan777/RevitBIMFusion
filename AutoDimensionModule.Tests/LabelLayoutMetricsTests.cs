using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelLayoutMetricsTests
{
    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    public void ReferenceHeightAddsMinimumClearance(int viewScale)
    {
        const double paperTextSizeFt = 0.0082021;
        double glyphHeight = paperTextSizeFt * viewScale;
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight);

        Assert.Equal(0.65, LabelLayoutConfig.FontAspectRatio, 9);
        Assert.Equal(3, LabelLayoutConfig.SampleCharCount, 9);
        Assert.Equal(0.05, LabelLayoutConfig.ReferencePadFactor, 9);
        Assert.Equal(1.1, LabelLayoutConfig.ReferenceHeightFactor, 9);
        Assert.Equal(glyphHeight * LabelLayoutConfig.ReferenceHeightFactor, metrics.Height, 9);
        Assert.Equal(glyphHeight * LabelLayoutConfig.ReferencePadFactor, metrics.BottomOffset, 9);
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
        Assert.Equal(2 * LabelLayoutConfig.ReferenceHeightFactor, metrics.Height, 9);
        Assert.Equal(2 * LabelLayoutConfig.ReferencePadFactor, metrics.BottomOffset, 9);
    }

    [Theory]
    [InlineData(1, false, 2)]
    [InlineData(2, false, 2)]
    [InlineData(3, false, 3)]
    [InlineData(4, false, 4)]
    [InlineData(5, false, 5)]
    [InlineData(7, false, 5)]
    [InlineData(1, true, 1)]
    [InlineData(2, true, 2)]
    [InlineData(7, true, 7)]
    [InlineData(12, true, 12)]
    public void ReferenceWidthAdaptsToValueLength(int charCount, bool overridden, double sampleChars)
    {
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight: 2);
        var glyphs = new TextGlyphMetrics(metrics.Width, metrics.Height, metrics.BottomOffset) { TextOffset = 0.6 };
        var text = new VisibleText(charCount, overridden);
        TextGlyphMetrics adapted = glyphs.ForText(text);
        Assert.Equal(sampleChars, LabelLayoutConfig.SampleChars(text), 9);
        Assert.Equal((2 * LabelLayoutConfig.FontAspectRatio * sampleChars) + (2 * metrics.BottomOffset), adapted.Width, 9);
        Assert.Equal(glyphs.Height, adapted.Height, 9);
        Assert.Equal(glyphs.TextOffset, adapted.TextOffset, 9);
        Assert.Equal(LabelLayoutConfig.InnerAlongStep(adapted.Width), adapted.ShiftSteps.Along, 9);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(5, false)]
    [InlineData(7, true)]
    public void PaddedReferenceSitsMidWidthOnTextPoint(int charCount, bool overridden)
    {
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight: 4);
        var glyphs = new TextGlyphMetrics(metrics.Width, metrics.Height, metrics.BottomOffset);
        TextGlyphMetrics adapted = glyphs.ForText(new VisibleText(charCount, overridden));
        var textPoint = new LabelPoint(10, 20);
        var label = new LayoutLabel(0, 0, 0, 0, textPoint, textPoint, new LabelPoint(1, 0), new LabelPoint(0, 1), adapted.Width, adapted.Height, adapted.BottomOffset);

        LabelBox box = LabelCandidates.Default(label).Box;
        Assert.Equal(adapted.Width, box.MaxX - box.MinX, 9);
        Assert.Equal(textPoint.X - box.MinX, box.MaxX - textPoint.X, 9);
    }

    [Fact]
    public void DragPointToGlyphBottomIsThreeTenthsHeight()
    {
        double glyphHeight = LabelLayoutConfig.SheetMmToModelFt(2.5, 100);
        Assert.Equal(
            LabelLayoutConfig.SheetMmToModelFt(75, 1),
            glyphHeight * LabelLayoutConfig.TextLineGapHeightFactor,
            9);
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
        var glyphs = new TextGlyphMetrics(metrics.Width, metrics.Height, metrics.BottomOffset);

        TextOutline outline = glyphs.CreateProxyOutline(textPoint, new XYZ(alongX, alongY, 0));
        Assert.Equal(textPoint, outline.TextPoint);
        Assert.Equal(metrics.BottomOffset, outline.BottomOffset, 9);
        Assert.Equal(metrics.Width, outline.Width, 9);
        Assert.Equal(metrics.Height, outline.Height, 9);
        Assert.Equal(4, outline.GlyphHeight, 9);

        double half = outline.GlyphHeight / 2;
        bool horizontal = Math.Abs(alongX) >= Math.Abs(alongY);
        if (horizontal)
        {
            Assert.Equal(10, outline.Center.X, 9);
            Assert.Equal(20 + half, outline.Center.Y, 9);
        }
        else
        {
            Assert.Equal(10 - half, outline.Center.X, 9);
            Assert.Equal(20, outline.Center.Y, 9);
        }
    }

    [Fact]
    public void ProxyBottomSitsThreeTenthsHeightAboveDragPoint()
    {
        const double glyphHeight = 4;
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight);
        var glyphs = new TextGlyphMetrics(metrics.Width, metrics.Height, metrics.BottomOffset)
        {
            TextOffset = glyphHeight * LabelLayoutConfig.TextLineGapHeightFactor,
        };
        Outline box = glyphs.CreateProxyOutline(new XYZ(10, 20, 0), XYZ.BasisX).ToOutline(0);
        double glyphBottom = 20 + (glyphHeight * LabelLayoutConfig.TextLineGapHeightFactor);
        Assert.Equal(glyphBottom - metrics.BottomOffset, box.MinimumPoint.Y, 9);
        Assert.Equal(glyphBottom + glyphHeight + metrics.BottomOffset, box.MaximumPoint.Y, 9);

        var position = new LabelPoint(10, 20);
        var label = new LayoutLabel(0, 0, 0, 1, position, position, new LabelPoint(1, 0), new LabelPoint(0, 1), metrics.Width, metrics.Height, metrics.BottomOffset)
        {
            TextOffset = glyphs.TextOffset,
        };
        LabelBox collision = LabelCandidates.Default(label).Box;
        Assert.Equal(box.MinimumPoint.X, collision.MinX, 9);
        Assert.Equal(box.MinimumPoint.Y, collision.MinY, 9);
        Assert.Equal(box.MaximumPoint.X, collision.MaxX, 9);
        Assert.Equal(box.MaximumPoint.Y, collision.MaxY, 9);
    }

    [Fact]
    public void ToOutlineDoesNotInflateClearanceAgain()
    {
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight: 4);
        var glyphs = new TextGlyphMetrics(metrics.Width, metrics.Height, metrics.BottomOffset);
        Outline box = glyphs.CreateProxyOutline(new XYZ(10, 20, 0), XYZ.BasisX).ToOutline(5);

        Assert.Equal(10 - (metrics.Width / 2), box.MinimumPoint.X, 9);
        Assert.Equal(20 - metrics.BottomOffset, box.MinimumPoint.Y, 9);
        Assert.Equal(10 + (metrics.Width / 2), box.MaximumPoint.X, 9);
        Assert.Equal(20 - metrics.BottomOffset + metrics.Height, box.MaximumPoint.Y, 9);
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
    public void RaisedRowsStepByOneAndHalfHeight()
    {
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight: 2);
        LabelShiftSteps shifts = LabelLayoutConfig.CreateShiftSteps(metrics.Width, metrics.Height);
        Assert.Equal(LabelLayoutConfig.RowPitch(metrics.Height), shifts.RowPitch, 9);

        var origin = new LabelPoint(0, 0);
        var withoutPitch = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), metrics.Width, metrics.Height);
        Assert.Equal(shifts.RowPitch, withoutPitch.Pitch, 9);

        var label = withoutPitch with { RowPitch = shifts.RowPitch };
        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.Build(label, new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive));
        LabelCandidate row1 = Assert.Single(candidates, candidate => candidate.Phase == 1 && candidate.Row == 1 && candidate.Step == 1 && candidate.Side > 0);
        LabelCandidate row2 = Assert.Single(candidates, candidate => candidate.Phase == 1 && candidate.Row == 2 && candidate.Step == 1 && candidate.Side > 0);
        Assert.Equal(shifts.RowPitch, row1.Position.Y, 9);
        Assert.Equal(LabelLayoutConfig.PerpOffset(2, shifts.RowPitch), row2.Position.Y, 9);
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
        Assert.Equal(shifts.RowPitch, raised.Position.Y, 9);
        Assert.Equal(LabelLayoutConfig.PerpOffset(2, shifts.RowPitch), raisedNext.Position.Y, 9);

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
        Assert.Equal(inner.Pitch, first.Position.Y, 9);
    }
}

using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelLayoutMetricsTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(0.8)]
    [InlineData(1.2)]
    public void ProxyWidthMultipliesWidthFactor(double widthFactor)
    {
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight: 2, widthFactor);
        Assert.Equal(2 * LabelLayoutConfig.FontAspectRatio * 3 * widthFactor, metrics.Width, 9);
        Assert.Equal(2 * LabelLayoutConfig.ReferenceHeightFactor, metrics.Height, 9);
        Assert.Equal(2 * LabelLayoutConfig.ReferenceBottomPadFactor, metrics.BottomPad, 9);
        Assert.Equal(2 * LabelLayoutConfig.ReferenceTopPadFactor, metrics.TopPad, 9);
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
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight: 2) with { GlyphLift = 0.6 };
        var text = new VisibleText(charCount, overridden);
        LabelMetrics adapted = metrics.WithVisibleTextWidth(text);
        Assert.Equal(sampleChars, LabelLayoutConfig.CalculateSampleCharacterCount(text), 9);
        Assert.Equal((2 * LabelLayoutConfig.FontAspectRatio * sampleChars), adapted.Width, 9);
        Assert.Equal(metrics.Height, adapted.Height, 9);
        Assert.Equal(metrics.GlyphLift, adapted.GlyphLift, 9);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(5, false)]
    [InlineData(7, true)]
    public void PaddedReferenceSitsMidWidthOnTextPoint(int charCount, bool overridden)
    {
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight: 4);
        LabelMetrics adapted = metrics.WithVisibleTextWidth(new VisibleText(charCount, overridden));
        var textPoint = new LabelPoint(10, 20);
        var label = new LayoutLabel(0, 0, 0, 0, textPoint, textPoint, new LabelPoint(1, 0), new LabelPoint(0, 1), adapted.Width, adapted.Height, adapted.BottomPad);

        XyBox box = LabelCandidates.CreateDefaultCandidate(label).Box;
        Assert.Equal(adapted.Width, box.MaxX - box.MinX, 9);
        Assert.Equal(textPoint.X - box.MinX, box.MaxX - textPoint.X, 9);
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

        TextOutline outline = metrics.CreateProxyOutline(textPoint, new XYZ(alongX, alongY, 0));
        Assert.Equal(textPoint, outline.TextPoint);
        Assert.Equal(metrics.BottomPad, outline.BottomPad, 9);
        Assert.Equal(metrics.Width, outline.Width, 9);
        Assert.Equal(metrics.Height, outline.Height, 9);
        Assert.Equal(4, outline.GlyphHeight, 9);

        double shift = (metrics.Height / 2) - metrics.BottomPad;
        bool horizontal = Math.Abs(alongX) >= Math.Abs(alongY);
        if (horizontal)
        {
            Assert.Equal(10, outline.Center.X, 9);
            Assert.Equal(20 + shift, outline.Center.Y, 9);
        }
        else
        {
            Assert.Equal(10 - shift, outline.Center.X, 9);
            Assert.Equal(20, outline.Center.Y, 9);
        }
    }

    [Fact]
    public void ToQuadDoesNotInflateClearanceAgain()
    {
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight: 4);
        XyBox box = metrics.CreateProxyOutline(new XYZ(10, 20, 0), XYZ.BasisX).ToQuad().Bounds;

        Assert.Equal(10 - (metrics.Width / 2), box.MinX, 9);
        Assert.Equal(20 - metrics.BottomPad, box.MinY, 9);
        Assert.Equal(10 + (metrics.Width / 2), box.MaxX, 9);
        Assert.Equal(20 - metrics.BottomPad + metrics.Height, box.MaxY, 9);
    }

    [Fact]
    public void PreferredSideDoesNotFlipGlyphUp()
    {
        var origin = new LabelPoint(0, 0);
        LayoutLabel plusV = new(0, 0, 0, 10, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, 0.4);
        LayoutLabel minusV = plusV with { Normal = new LabelPoint(0, -1) };

        LabelCandidate plus = LabelCandidates.CreateDefaultCandidate(plusV);
        LabelCandidate minus = LabelCandidates.CreateDefaultCandidate(minusV);

        Assert.Equal(plus.Box, minus.Box);
        Assert.Equal(plus.Position, minus.Position);
        Assert.Equal(-0.4, plus.Box.MinY, 8);
        Assert.Equal(0.6, plus.Box.MaxY, 8);
    }

    [Fact]
    public void ShortLineTriesRowOneOnBothAlongSidesBeforeRowTwo()
    {
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(UnitManager.MmToFoot(2.5 * 100));
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), metrics.Width, metrics.Height, metrics.BottomPad);
        List<LabelCandidate> slots = LabelCandidates.BuildCandidates(label, new LabelRole(LabelKind.LineShort, AlongDirection.Positive)).ToList();
        int inner = slots.FindIndex(candidate => candidate.Row == 1 && candidate.Side > 0 && candidate.AlongShift < 0);
        int outerSecond = slots.FindIndex(candidate => candidate.Row == 2 && candidate.Side > 0 && candidate.AlongShift > 0);
        Assert.True(inner >= 0, "row 1 inner slot missing");
        Assert.True(outerSecond >= 0, "row 2 outward slot missing");
        Assert.True(inner < outerSecond);
    }

    [Theory]
    [InlineData(50, 2.5)]
    [InlineData(100, 2.5)]
    [InlineData(100, 5)]
    public void DefaultPitchesAreHalfHeightAlongAndOneAndHalfHeightAcross(int viewScale, double textSizeMm)
    {
        double glyphHeight = UnitManager.MmToFoot(textSizeMm * viewScale);
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight);
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), metrics.Width, metrics.Height, metrics.BottomPad);
        Assert.Equal(0.5 * metrics.Height, label.AlongPitch, 9);
        Assert.Equal(1.5 * metrics.Height, label.RowPitch, 9);
        var terminalRole = new LabelRole(LabelKind.LineShort, AlongDirection.Positive);
        IReadOnlyList<LabelCandidate> terminals = LabelCandidates.BuildCandidates(label, terminalRole);
        LabelCandidate staff = Assert.Single(terminals, candidate => candidate.Row == 0 && candidate.Step == 1);
        LabelCandidate raised = Assert.Single(terminals, candidate => candidate.Row == 1 && candidate.Step == 1 && candidate.Side > 0 && candidate.AlongShift > 0);
        LabelCandidate raisedNext = Assert.Single(terminals, candidate => candidate.Row == 2 && candidate.Step == 1 && candidate.Side > 0 && candidate.AlongShift > 0);
        Assert.Equal(1.25 * metrics.Height, staff.Position.X, 9);
        Assert.Equal(1.25 * metrics.Height, raised.Position.X, 9);
        Assert.Equal(1.25 * metrics.Height, raised.Position.Y, 9);
        Assert.Equal(2.75 * metrics.Height, raisedNext.Position.Y, 9);

        var innerRole = new LabelRole(LabelKind.RowShort, AlongDirection.None);
        IReadOnlyList<LabelCandidate> inners = LabelCandidates.BuildCandidates(label, innerRole);
        LabelCandidate shifted = Assert.Single(inners, candidate => candidate.Side == 1 && candidate.Row == 1 && candidate.Step == 1 && candidate.AlongShift > 0);
        Assert.Equal(1.25 * metrics.Height, shifted.Position.X, 9);
    }
}

using AutoDimensionModule.Services;
using Xunit;
using Autodesk.Revit.DB;

namespace AutoDimensionModule.Tests;

public class DimensionTextOutlineTests
{
    [Fact]
    public void DisplayedTextJoinsNonEmptyDimensionLines()
    {
        string text = TextOutlineSizing.FormatDisplayText("верх", "префикс ", "125", " мм", "низ");

        Assert.Equal($"верх{Environment.NewLine}префикс 125 мм{Environment.NewLine}низ", text);
    }

    [Fact]
    public void DisplayedTextReturnsEmptyWhenEveryLineIsEmpty()
    {
        string text = TextOutlineSizing.FormatDisplayText(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);

        Assert.Equal(string.Empty, text);
    }

    [Fact]
    public void ExactGlyphOutlineUsesMeasuredSizeAndTextOffset()
    {
        var planned = new TextOutline(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 12, 8);
        var metrics = new DimensionTextGlyphMetrics(Width: 7, Height: 4, TextOffset: 2);

        TextOutline actual = metrics.CreateOutline(
            planned, new XYZ(10, 20, 0), onCurve: true);

        Assert.Equal(new XYZ(10, 24, 0), actual.Center);
        Assert.Equal(new XYZ(1, 0, 0), actual.Along);
        Assert.Equal(7, actual.Width);
        Assert.Equal(4, actual.Height);
    }

    [Fact]
    public void OffCurveGlyphOutlineStaysAtDragPointAndKeepsAlong()
    {
        var planned = new TextOutline(new XYZ(0, 0, 0), new XYZ(1, 1, 0), 12, 8);
        var metrics = new DimensionTextGlyphMetrics(Width: 7, Height: 4, TextOffset: 2);

        TextOutline actual = metrics.CreateOutline(
            planned, new XYZ(10, 20, 0), onCurve: false);

        Assert.Equal(new XYZ(10, 20, 0), actual.Center);
        Assert.Equal(new XYZ(1, 1, 0), actual.Along);
        Assert.Equal(7, actual.Width);
        Assert.Equal(4, actual.Height);
    }

    [Fact]
    public void GlyphOutlineCopiesTemplateAnchorOffsetIntoTheDimensionFrame()
    {
        var planned = new TextOutline(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 12, 8);
        var metrics = new DimensionTextGlyphMetrics(
            Width: 7, Height: 4, TextOffset: 2, CenterFromAnchor: new XYZ(1, -0.5, 0));

        TextOutline offCurve = metrics.CreateOutline(
            planned, new XYZ(10, 20, 0), onCurve: false);
        TextOutline onCurve = metrics.CreateOutline(
            planned, new XYZ(10, 20, 0), onCurve: true);

        Assert.Equal(new XYZ(11, 19.5, 0), offCurve.Center);
        Assert.Equal(new XYZ(11, 23.5, 0), onCurve.Center);
        Assert.Equal(new XYZ(1, 0, 0), offCurve.Along);
    }

    [Fact]
    public void WorldBoxMatchesCornerExtents()
    {
        var text = new TextOutline(new XYZ(3, -2, 0), new XYZ(1, 1, 0), 8, 4);
        PlanElementOutline fromCorners = PlanElementOutline.FromCorners(text.Corners());
        PlanElementOutline fromBox = text.ToWorldBox();

        Assert.Equal(fromCorners.Min.X, fromBox.Min.X, precision: 9);
        Assert.Equal(fromCorners.Min.Y, fromBox.Min.Y, precision: 9);
        Assert.Equal(fromCorners.Max.X, fromBox.Max.X, precision: 9);
        Assert.Equal(fromCorners.Max.Y, fromBox.Max.Y, precision: 9);
    }

    [Fact]
    public void RecenterUsesThePositionConfirmedByRevitWithoutChangingTheGlyphEnvelope()
    {
        var planned = new TextOutline(new XYZ(3, -2, 0), new XYZ(1, 1, 0), 8, 4);
        var actualTextPosition = new XYZ(10, 5, 0);

        TextOutline actual = planned.WithCenter(actualTextPosition);

        Assert.Equal(actualTextPosition, actual.Center);
        Assert.Equal(new XYZ(1, 1, 0), actual.Along);
        Assert.Equal(8, actual.Width);
        Assert.Equal(4, actual.Height);
    }

    [Fact]
    public void GlyphCenterMovesFromDragPointAlongTheConfirmedNormal()
    {
        var outline = new TextOutline(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 8, 4);

        TextOutline actual = outline.WithGlyphCenter(
            new XYZ(10, 20, 0), new XYZ(0, -2, 0), 7);

        Assert.Equal(new XYZ(10, 13, 0), actual.Center);
        Assert.Equal(8, actual.Width);
        Assert.Equal(4, actual.Height);
    }

    [Fact]
    public void GlyphCenterMovesFromDragPointAlongThePositiveConfirmedNormal()
    {
        var outline = new TextOutline(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 8, 4);

        TextOutline actual = outline.WithGlyphCenter(
            new XYZ(10, 20, 0), new XYZ(0, 2, 0), 7);

        Assert.Equal(new XYZ(10, 27, 0), actual.Center);
    }

    [Fact]
    public void GlyphCenterUsesOutlinePerpendicularWhenCurveNormalIsZero()
    {
        var outline = new TextOutline(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 8, 4);

        TextOutline actual = outline.WithGlyphCenter(
            new XYZ(10, 20, 0), XYZ.Zero, 7);

        Assert.Equal(new XYZ(10, 27, 0), actual.Center);
    }

    [Fact]
    public void TouchingTextOutlinesCollide()
    {
        var left = new TextOutline(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 10, 4);
        var right = new TextOutline(new XYZ(10, 0, 0), new XYZ(1, 0, 0), 10, 4);

        Assert.True(left.Intersects(right));
    }

    [Fact]
    public void SeparateTextOutlinesDoNotCollide()
    {
        var first = new TextOutline(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 10, 4);
        var second = new TextOutline(new XYZ(10.001, 0, 0), new XYZ(1, 0, 0), 10, 4);

        Assert.False(first.Intersects(second));
    }

    [Fact]
    public void RotatedTextOutlineCollidesWithAxisAlignedColumnOutline()
    {
        var text = new TextOutline(new XYZ(0, 0, 0), new XYZ(1, 1, 0), 8, 4);
        var column = new PlanElementOutline(new XYZ(2, -1, 0), new XYZ(4, 1, 0));

        Assert.True(text.Intersects(column));
    }

    [Fact]
    public void SearchAreaExtendsLineByOneAndHalfMetersAlongAndThreeMetersAcross()
    {
        var area = DimensionTextSearchArea.FromLine(
            new XYZ(0, 0, 0), new XYZ(10, 0, 0),
            alongMargin: 1.5, perpendicularMargin: 3);

        Assert.True(area.Intersects(new PlanElementOutline(new XYZ(-1.6, 0, 0), new XYZ(-1.5, 0.1, 0))));
        Assert.True(area.Intersects(new PlanElementOutline(new XYZ(5, 2.9, 0), new XYZ(5.1, 3, 0))));
        Assert.False(area.Intersects(new PlanElementOutline(new XYZ(5, 3.001, 0), new XYZ(5.1, 3.1, 0))));
    }

    [Fact]
    public void SameChainTextOutsideSearchAreaStillCountsAsObstacle()
    {
        var area = DimensionTextSearchArea.FromLine(
            new XYZ(0, 0, 0), new XYZ(10, 0, 0),
            alongMargin: 1.5, perpendicularMargin: 3);
        var outsideExisting = new TextOutline(new XYZ(100, 0, 0), new XYZ(1, 0, 0), 10, 4);
        var insideExisting = new TextOutline(new XYZ(5, 0, 0), new XYZ(1, 0, 0), 2, 2);
        var outsideSameChain = new TextOutline(new XYZ(-20, 0, 0), new XYZ(1, 0, 0), 10, 4);

        IReadOnlyList<TextOutline> nearby = area.SelectTextObstacles(
            [outsideExisting, insideExisting, outsideSameChain],
            chainStartIndex: 2);

        Assert.Equal([insideExisting, outsideSameChain], nearby);
    }
}

using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionTextOutlineTests
{
    [Fact]
    public void DisplayedTextJoinsNonEmptyDimensionLines()
    {
        string text = DimensionTextDisplayText.Format("верх", "префикс ", "125", " мм", "низ");

        Assert.Equal($"верх{Environment.NewLine}префикс 125 мм{Environment.NewLine}низ", text);
    }

    [Fact]
    public void DisplayedTextReturnsEmptyWhenEveryLineIsEmpty()
    {
        string text = DimensionTextDisplayText.Format(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);

        Assert.Equal(string.Empty, text);
    }

    [Fact]
    public void ExactGlyphOutlineUsesMeasuredSizeAndTextOffset()
    {
        var planned = new TextOutline(new TopologyPoint(0, 0), new TopologyPoint(1, 0), 12, 8);
        var metrics = new DimensionTextGlyphMetrics(Width: 7, Height: 4, TextOffset: 2);

        TextOutline actual = metrics.CreateOutline(
            planned, new TopologyPoint(10, 20), onCurve: true);

        Assert.Equal(new TopologyPoint(10, 24), actual.Center);
        Assert.Equal(new TopologyPoint(1, 0), actual.Along);
        Assert.Equal(7, actual.Width);
        Assert.Equal(4, actual.Height);
    }

    [Fact]
    public void OffCurveGlyphOutlineStaysAtDragPointAndKeepsAlong()
    {
        var planned = new TextOutline(new TopologyPoint(0, 0), new TopologyPoint(1, 1), 12, 8);
        var metrics = new DimensionTextGlyphMetrics(Width: 7, Height: 4, TextOffset: 2);

        TextOutline actual = metrics.CreateOutline(
            planned, new TopologyPoint(10, 20), onCurve: false);

        Assert.Equal(new TopologyPoint(10, 20), actual.Center);
        Assert.Equal(new TopologyPoint(1, 1), actual.Along);
        Assert.Equal(7, actual.Width);
        Assert.Equal(4, actual.Height);
    }

    [Fact]
    public void GlyphOutlineCopiesTemplateAnchorOffsetIntoTheDimensionFrame()
    {
        var planned = new TextOutline(new TopologyPoint(0, 0), new TopologyPoint(1, 0), 12, 8);
        var metrics = new DimensionTextGlyphMetrics(
            Width: 7, Height: 4, TextOffset: 2, CenterFromAnchor: new TopologyPoint(1, -0.5));

        TextOutline offCurve = metrics.CreateOutline(
            planned, new TopologyPoint(10, 20), onCurve: false);
        TextOutline onCurve = metrics.CreateOutline(
            planned, new TopologyPoint(10, 20), onCurve: true);

        Assert.Equal(new TopologyPoint(11, 19.5), offCurve.Center);
        Assert.Equal(new TopologyPoint(11, 23.5), onCurve.Center);
        Assert.Equal(new TopologyPoint(1, 0), offCurve.Along);
    }

    [Fact]
    public void ReferenceOutlineRetainsTheLargestTextOffset()
    {
        var sizing = new TextOutlineSizing(Width: 10, Height: 4, Clearance: 1.5);

        Assert.Equal(1.5, sizing.Clearance);
    }

    [Fact]
    public void WorldBoxMatchesCornerExtents()
    {
        var text = new TextOutline(new TopologyPoint(3, -2), new TopologyPoint(1, 1), 8, 4);
        PlanElementOutline fromCorners = PlanElementOutline.FromCorners(text.Corners());
        PlanElementOutline fromBox = text.ToWorldBox();
        PlanElementOutline from2DBox = text.To2DBoundingBox();

        Assert.Equal(fromCorners.Min.X, fromBox.Min.X, precision: 9);
        Assert.Equal(fromCorners.Min.Y, fromBox.Min.Y, precision: 9);
        Assert.Equal(fromCorners.Max.X, fromBox.Max.X, precision: 9);
        Assert.Equal(fromCorners.Max.Y, fromBox.Max.Y, precision: 9);
        Assert.Equal(1, from2DBox.Min.X, precision: 9);
        Assert.Equal(-4, from2DBox.Min.Y, precision: 9);
        Assert.Equal(5, from2DBox.Max.X, precision: 9);
        Assert.Equal(0, from2DBox.Max.Y, precision: 9);
    }

    [Fact]
    public void RecenterUsesThePositionConfirmedByRevitWithoutChangingTheGlyphEnvelope()
    {
        var planned = new TextOutline(new TopologyPoint(3, -2), new TopologyPoint(1, 1), 8, 4);
        var actualTextPosition = new TopologyPoint(10, 5);

        TextOutline actual = planned.WithCenter(actualTextPosition);

        Assert.Equal(actualTextPosition, actual.Center);
        Assert.Equal(new TopologyPoint(1, 1), actual.Along);
        Assert.Equal(8, actual.Width);
        Assert.Equal(4, actual.Height);
    }

    [Fact]
    public void GlyphCenterMovesFromDragPointAlongTheConfirmedNormal()
    {
        var outline = new TextOutline(new TopologyPoint(0, 0), new TopologyPoint(1, 0), 8, 4);

        TextOutline actual = outline.WithGlyphCenter(
            new TopologyPoint(10, 20), new TopologyPoint(0, -2), 7);

        Assert.Equal(new TopologyPoint(10, 13), actual.Center);
        Assert.Equal(8, actual.Width);
        Assert.Equal(4, actual.Height);
    }

    [Fact]
    public void GlyphCenterMovesFromDragPointAlongThePositiveConfirmedNormal()
    {
        var outline = new TextOutline(new TopologyPoint(0, 0), new TopologyPoint(1, 0), 8, 4);

        TextOutline actual = outline.WithGlyphCenter(
            new TopologyPoint(10, 20), new TopologyPoint(0, 2), 7);

        Assert.Equal(new TopologyPoint(10, 27), actual.Center);
    }

    [Fact]
    public void GlyphCenterUsesOutlinePerpendicularWhenCurveNormalIsZero()
    {
        var outline = new TextOutline(new TopologyPoint(0, 0), new TopologyPoint(1, 0), 8, 4);

        TextOutline actual = outline.WithGlyphCenter(
            new TopologyPoint(10, 20), default, 7);

        Assert.Equal(new TopologyPoint(10, 27), actual.Center);
    }

    [Fact]
    public void TouchingTextOutlinesCollide()
    {
        var left = new TextOutline(new TopologyPoint(0, 0), new TopologyPoint(1, 0), 10, 4);
        var right = new TextOutline(new TopologyPoint(10, 0), new TopologyPoint(1, 0), 10, 4);

        Assert.True(left.Intersects(right));
    }

    [Fact]
    public void SeparateTextOutlinesDoNotCollide()
    {
        var first = new TextOutline(new TopologyPoint(0, 0), new TopologyPoint(1, 0), 10, 4);
        var second = new TextOutline(new TopologyPoint(10.001, 0), new TopologyPoint(1, 0), 10, 4);

        Assert.False(first.Intersects(second));
    }

    [Fact]
    public void RotatedTextOutlineCollidesWithAxisAlignedColumnOutline()
    {
        var text = new TextOutline(new TopologyPoint(0, 0), new TopologyPoint(1, 1), 8, 4);
        var column = new PlanElementOutline(new TopologyPoint(2, -1), new TopologyPoint(4, 1));

        Assert.True(text.Intersects(column));
    }

    [Fact]
    public void SearchAreaExtendsLineByOneAndHalfMetersAlongAndThreeMetersAcross()
    {
        var area = DimensionTextSearchArea.FromLine(
            new TopologyPoint(0, 0), new TopologyPoint(10, 0),
            alongMargin: 1.5, perpendicularMargin: 3);

        Assert.True(area.Intersects(new PlanElementOutline(new TopologyPoint(-1.6, 0), new TopologyPoint(-1.5, 0.1))));
        Assert.True(area.Intersects(new PlanElementOutline(new TopologyPoint(5, 2.9), new TopologyPoint(5.1, 3))));
        Assert.False(area.Intersects(new PlanElementOutline(new TopologyPoint(5, 3.001), new TopologyPoint(5.1, 3.1))));
    }

    [Fact]
    public void SameChainTextOutsideSearchAreaStillCountsAsObstacle()
    {
        var area = DimensionTextSearchArea.FromLine(
            new TopologyPoint(0, 0), new TopologyPoint(10, 0),
            alongMargin: 1.5, perpendicularMargin: 3);
        var outsideExisting = new TextOutline(new TopologyPoint(100, 0), new TopologyPoint(1, 0), 10, 4);
        var insideExisting = new TextOutline(new TopologyPoint(5, 0), new TopologyPoint(1, 0), 2, 2);
        var outsideSameChain = new TextOutline(new TopologyPoint(-20, 0), new TopologyPoint(1, 0), 10, 4);

        IReadOnlyList<TextOutline> nearby = area.SelectTextObstacles(
            [outsideExisting, insideExisting, outsideSameChain],
            chainStartIndex: 2);

        Assert.Equal([insideExisting, outsideSameChain], nearby);
    }
}

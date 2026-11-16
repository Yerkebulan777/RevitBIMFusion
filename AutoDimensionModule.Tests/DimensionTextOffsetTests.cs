using Autodesk.Revit.DB;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionTextOffsetTests
{
    [Theory]
    [InlineData(50, 1, 0)]
    [InlineData(100, 1, 0)]
    [InlineData(100, -1, 0)]
    [InlineData(50, 0, 1)]
    [InlineData(100, 0, -1)]
    public void TypeOffsetRaisesBothBoxesWithoutMovingDragPoint(int scale, double x, double y)
    {
        double height = UnitManager.MmToFoot(2.5 * scale);
        double offset = UnitManager.MmToFoot(0.8 * scale);
        var metrics = new LabelMetrics(height, 3) { GlyphLift = offset };
        var point = new XYZ(10, 20, 0);
        TextOutline outline = metrics.CreateProxyOutline(point, new XYZ(x, y, 0));
        XyBox box = outline.ToQuad().Bounds;
        var position = new LabelPoint(point.X, point.Y);
        var along = new LabelPoint(outline.Axis.X, outline.Axis.Y);
        var normal = new LabelPoint(-along.Y, along.X);
        var label = new LayoutLabel(0, 0, 0, 10, position, position, along, normal, metrics.Width, metrics.Height)
        {
            GlyphLift = offset,
        };
        LabelCandidate candidate = LabelCandidates.CreateDefaultCandidate(label);

        Assert.Equal(point, outline.TextPoint);
        Assert.Equal(position, candidate.Position);
        Assert.Equal(height, outline.GlyphHeight, 9);
        Assert.Equal(box.MinX, candidate.Box.MinX, 9);
        Assert.Equal(box.MinY, candidate.Box.MinY, 9);
        Assert.Equal(box.MaxX, candidate.Box.MaxX, 9);
        Assert.Equal(box.MaxY, candidate.Box.MaxY, 9);
        if (x != 0)
        {
            Assert.Equal(20 + offset, box.MinY, 9);
            Assert.Equal(20 + offset + height, box.MaxY, 9);
        }
        else
        {
            Assert.Equal(10 - offset, box.MaxX, 9);
            Assert.Equal(10 - offset - height, box.MinX, 9);
        }
    }

    [Fact]
    public void OffsetMovesEveryCandidateBoxButKeepsLeaderAndPlacement()
    {
        var position = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, position, position, new LabelPoint(1, 0), new LabelPoint(0, -1), 3, 1);
        var role = new LabelRole(LabelKind.ChainEndShort, AlongDirection.Both);
        var original = LabelCandidates.BuildCandidates(label, role);
        var shifted = LabelCandidates.BuildCandidates(label with { GlyphLift = 0.4 }, role);
        Assert.NotEmpty(original);
        Assert.Equal(original.Count, shifted.Count);
        for (int i = 0; i < original.Count; i++)
        {
            Assert.Equal(original[i].Position, shifted[i].Position);
            Assert.Equal(original[i].End, shifted[i].End);
            Assert.Equal(original[i].Elbow, shifted[i].Elbow);
            Assert.Equal(original[i].Box.MinX, shifted[i].Box.MinX, 9);
            Assert.Equal(original[i].Box.MaxX, shifted[i].Box.MaxX, 9);
            Assert.Equal(original[i].Box.MinY + 0.4, shifted[i].Box.MinY, 9);
            Assert.Equal(original[i].Box.MaxY + 0.4, shifted[i].Box.MaxY, 9);
        }
    }
}

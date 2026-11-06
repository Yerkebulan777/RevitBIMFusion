using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class RowShortGridRemovalTests
{
    private const double DummyLabelWidthFt = 0.5; // ~152.4 mm

    [Fact]
    public void ExtremeGridAtStartOfChainIsPreservedEvenWithShortSegment()
    {
        // Grid at 0 mm (extreme), Wall at 100 mm, Wall at 2000 mm
        var witnesses = new[]
        {
            Face(0, 10, isGrid: true),
            Face(100, 20, isGrid: false),
            Face(2000, 30, isGrid: false),
        };

        int[] kept = PlanGridRemoval.FilterRowShortGridIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1, 2], kept);
    }

    [Fact]
    public void ExtremeGridAtEndOfChainIsPreservedEvenWithShortSegment()
    {
        // Wall at 0 mm, Wall at 1900 mm, Grid at 2000 mm (extreme)
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(1900, 20, isGrid: false),
            Face(2000, 30, isGrid: true),
        };

        int[] kept = PlanGridRemoval.FilterRowShortGridIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1, 2], kept);
    }

    [Fact]
    public void InteriorGridWithShortLeftSegmentIsRemoved()
    {
        // Wall at 0 mm, Grid at 100 mm (internal, 0..100 < ~152 mm), Wall at 2000 mm
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(100, 20, isGrid: true),
            Face(2000, 30, isGrid: false),
        };

        long removedId = 0;
        int[] kept = PlanGridRemoval.FilterRowShortGridIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1),
            id => removedId = id);

        Assert.Equal([0, 2], kept);
        Assert.Equal(20L, removedId);
    }

    [Fact]
    public void InteriorGridWithShortRightSegmentIsRemoved()
    {
        // Wall at 0 mm, Grid at 1900 mm (internal, 1900..2000 < ~152 mm), Wall at 2000 mm
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(1900, 20, isGrid: true),
            Face(2000, 30, isGrid: false),
        };

        long removedId = 0;
        int[] kept = PlanGridRemoval.FilterRowShortGridIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1),
            id => removedId = id);

        Assert.Equal([0, 2], kept);
        Assert.Equal(20L, removedId);
    }

    [Fact]
    public void InteriorGridWithLongSegmentsOnBothSidesIsPreserved()
    {
        // Wall at 0 mm, Grid at 1500 mm (internal, 1500 > ~152 mm on both sides), Wall at 3000 mm
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(1500, 20, isGrid: true),
            Face(3000, 30, isGrid: false),
        };

        int[] kept = PlanGridRemoval.FilterRowShortGridIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1, 2], kept);
    }

    [Fact]
    public void TwoInteriorGridsFirstShortRemovedSecondBecomesLongAndIsPreserved()
    {
        // Wall at 0 mm, Grid 1 at 100 mm (short left 100), Grid 2 at 1500 mm, Wall at 3000 mm
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(100, 20, isGrid: true),
            Face(1500, 30, isGrid: true),
            Face(3000, 40, isGrid: false),
        };

        var removedIds = new List<long>();
        int[] kept = PlanGridRemoval.FilterRowShortGridIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1),
            removedIds.Add);

        Assert.Single(removedIds);
        Assert.Equal(20L, removedIds[0]);
        Assert.Equal([0, 2, 3], kept);
    }

    [Fact]
    public void ChainWithNoGridsRemainsUnchanged()
    {
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(100, 20, isGrid: false),
            Face(2000, 30, isGrid: false),
        };

        int[] kept = PlanGridRemoval.FilterRowShortGridIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1, 2], kept);
    }

    [Fact]
    public void TwoFacesChainRemainsUnchanged()
    {
        var witnesses = new[]
        {
            Face(0, 10, isGrid: false),
            Face(100, 20, isGrid: true),
        };

        int[] kept = PlanGridRemoval.FilterRowShortGridIndices(
            witnesses,
            _ => DummyLabelWidthFt,
            new LabelPoint(1, 0),
            new LabelPoint(0, 1));

        Assert.Equal([0, 1], kept);
    }

    private static WitnessFact Face(double alongMm, long hostId, bool isGrid) =>
        new(alongMm, -100, 100, hostId, isGrid ? WitnessHost.Grid : WitnessHost.Crossing);
}

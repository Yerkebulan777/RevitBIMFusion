using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelRoomStayTests
{
    [Fact]
    public void IsolatedShortPrefersAlongSlotStillInRoom()
    {
        LayoutLabel label = Short(0);
        LabelLayoutResult unconstrained = Run([label]);
        Assert.True(unconstrained.Placements[0]!.AlongShift < 0);

        LabelLayoutResult constrained = Run([label with { StaysInRoom = point => point.X >= 0 }]);
        Assert.Equal(0, constrained.UnresolvedCount);
        Assert.True(constrained.Placements[0]!.AlongShift > 0);
        Assert.Equal(0, constrained.Placements[0]!.OutOfRoom);
        Assert.Equal(1, constrained.Placements[0]!.Side);
    }

    [Fact]
    public void IsolatedShortFallsBackOutsideWhenRoomHasNoFreeSlot()
    {
        LayoutLabel label = Short(0);
        LabelLayoutResult unconstrained = Run([label]);
        LabelLayoutResult constrained = Run([label with { StaysInRoom = point => Math.Abs(point.X) < 0.5 && Math.Abs(point.Y) < 0.5 }]);
        Assert.Equal(0, constrained.UnresolvedCount);
        Assert.Equal(unconstrained.Placements[0]!.AlongShift, constrained.Placements[0]!.AlongShift);
        Assert.Equal(1, constrained.Placements[0]!.OutOfRoom);
    }

    [Fact]
    public void SameSideOutsideBeatsOppositeSideInside()
    {
        LayoutLabel label = Short(0) with { StaysInRoom = point => point.Y <= 0 && Math.Abs(point.X) <= 2 };
        LabelLayoutResult result = Run([label]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(1, result.Placements[0]!.Side);
        Assert.True(result.Placements[0]!.AlongShift < 0);
        Assert.Equal(1, result.Placements[0]!.OutOfRoom);
    }

    [Fact]
    public void FitStaysOnStaffWhenRoomConstraintPresent()
    {
        var label = new LayoutLabel(0, 0, 0, 10, new LabelPoint(0, 0), new LabelPoint(0, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "f")
        {
            StaysInRoom = _ => false,
        };
        LabelLayoutResult result = Run([label]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.False(result.Placements[0]!.HasLeader);
        Assert.Equal(0, result.Placements[0]!.AlongShift);
    }

    private static LayoutLabel Short(int id) =>
        new(id, 0, 0, 0.7, new LabelPoint(0, 0), new LabelPoint(0, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: $"s{id}");

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels)
    {
        IReadOnlyList<LabelBox> empty = [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(empty, labels.Count).ToArray(), TimeSpan.FromMilliseconds(500));
    }
}

using AutoDimensionModule.Services.TextLayout;
using Xunit;
using static AutoDimensionModule.Tests.LabelLayoutTestKit;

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

    // Ряд 1: позиция текста y = 1,5, центр рамки y = 2. Помещение — по центру рамки.
    [Fact]
    public void RoomIsCheckedAtTheTextFrameCenter()
    {
        LayoutLabel label = Short(0) with { StaysInRoom = point => point.Y > 1.8 && point.Y < 2.2 };
        LabelLayoutResult result = RunWithBlockedLine(label);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[0]!.OutOfRoom);
        Assert.Equal(1, result.Placements[0]!.Row);
        Assert.Equal(1, result.Placements[0]!.Side);
    }

    [Fact]
    public void OppositeSideInsideBeatsSameSideOutside()
    {
        LayoutLabel label = Short(0) with { StaysInRoom = point => point.Y < 0 && Math.Abs(point.X) <= 4 };
        LabelLayoutResult result = RunWithBlockedLine(label);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(-1, result.Placements[0]!.Side);
        Assert.Equal(0, result.Placements[0]!.OutOfRoom);
    }

    // Столбик над краевым «200»: ряд S2 внутри помещения, ряд S1 выше — снаружи. S1 ищет своё место в помещении, а не в столбик.
    [Fact]
    public void ColumnOutsideTheRoomYieldsToOwnSlotInside()
    {
        static bool Room(LabelPoint point) => point.Y < 2.5;
        LayoutLabel[] chain =
        [
            Chain(0, 0, 5, 10),
            Chain(1, 1, 9.65, 0.7),
            Chain(2, 2, 10.35, 0.7) with { StaysInRoom = Room },
            Chain(3, 3, 11.05, 0.7) with { StaysInRoom = Room },
            Chain(4, 4, 11.8, 0.8),
        ];
        LabelLayoutResult unconstrained = Run([.. chain.Select(label => label with { StaysInRoom = LayoutLabel.AnyPoint })]);
        Assert.True(unconstrained.Placements[2]!.Row > unconstrained.Placements[3]!.Row);
        Assert.Equal(unconstrained.Placements[2]!.Side, unconstrained.Placements[3]!.Side);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[2]!.OutOfRoom);
        Assert.Equal(0, result.Placements[3]!.OutOfRoom);
    }

    private static LayoutLabel Short(int id) =>
        new(id, 0, 0, 0.7, new LabelPoint(0, 0), new LabelPoint(0, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: $"s{id}");

    private static LabelLayoutResult RunWithBlockedLine(LayoutLabel label)
    {
        LabelRole role = LabelClassifier.Classify([label])[0];
        LabelQuad[] blocked = [.. LabelCandidates.Build(label, role).Where(candidate => candidate.Row == 0).Select(candidate => candidate.Frame)];
        return LabelBatchLayout.Run([label], [blocked]);
    }

    private static LayoutLabel Chain(int id, int sequence, double x, double length) =>
        new(id, 0, sequence, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c", CharCount: 3);
}

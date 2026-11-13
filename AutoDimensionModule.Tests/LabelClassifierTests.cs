using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelClassifierTests
{
    [Fact]
    public void EqualityToFitThresholdIsLong()
    {
        LayoutLabel equal = Label(0, length: 3, width: 3);
        LayoutLabel shorter = Label(1, length: 2.999, width: 3);
        Assert.True(LabelClassifier.FitsOnSegment(equal));
        Assert.False(LabelClassifier.FitsOnSegment(shorter));
        Assert.Equal(LabelKind.Fit, LabelClassifier.ClassifyLabels([equal])[0].Kind);
        Assert.Equal(LabelKind.LineShort, LabelClassifier.ClassifyLabels([shorter])[0].Kind);
    }

    [Fact]
    public void SingleShortAllowsBothAlongDirections()
    {
        LabelRole role = LabelClassifier.ClassifyLabels([Label(0, length: 1)])[0];
        Assert.Equal(LabelKind.LineShort, role.Kind);
        Assert.Equal(AlongDirection.Both, role.Directions);
    }

    [Fact]
    public void GroupsSplitFromTheirCenterAndChainEndsGoOutward()
    {
        LayoutLabel[] chain =
        [
            Label(0, sequence: 0, length: 1),
            Label(1, sequence: 1, length: 1),
            Label(2, sequence: 2, length: 10),
            Label(3, sequence: 3, length: 1),
            Label(4, sequence: 4, length: 1),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(new LabelRole(LabelKind.LineShort, AlongDirection.Negative) { GroupPartnerIndex = 1 }, roles[0]);
        Assert.Equal(new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive) { LineDirections = AlongDirection.Positive, LineNeighborIndex = 2, GroupEdge = true, GroupPartnerIndex = 0 }, roles[1]);
        Assert.Equal(new LabelRole(LabelKind.Fit, AlongDirection.None), roles[2]);
        Assert.Equal(new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Negative) { LineDirections = AlongDirection.Negative, LineNeighborIndex = 2, GroupEdge = true, GroupPartnerIndex = 4 }, roles[3]);
        Assert.Equal(new LabelRole(LabelKind.LineShort, AlongDirection.Positive) { GroupPartnerIndex = 3 }, roles[4]);
    }

    [Fact]
    public void AllShortChainSplitsAtTheMiddle()
    {
        LayoutLabel[] chain =
        [
            Label(0, sequence: 0, length: 1),
            Label(1, sequence: 1, length: 1),
            Label(2, sequence: 2, length: 1),
            Label(3, sequence: 3, length: 1),
            Label(4, sequence: 4, length: 1),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(new LabelRole(LabelKind.LineShort, AlongDirection.Negative), roles[0]);
        Assert.Equal(new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Negative), roles[1]);
        Assert.Equal(new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive), roles[2]);
        Assert.Equal(new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive), roles[3]);
        Assert.Equal(new LabelRole(LabelKind.LineShort, AlongDirection.Positive), roles[4]);
    }

    [Fact]
    public void RoomlessGroupHalvesLeaveCenterAndLoneHeadsTowardLineCenter()
    {
        LayoutLabel[] chain =
        [
            Label(0, sequence: 0, length: 1) with { StaysInRoom = null },
            Label(1, sequence: 1, length: 10),
            Label(2, sequence: 2, length: 1) with { StaysInRoom = null },
            Label(3, sequence: 3, length: 1) with { StaysInRoom = null },
            Label(4, sequence: 4, length: 10),
            Label(5, sequence: 5, length: 10),
            Label(6, sequence: 6, length: 8),
            Label(7, sequence: 7, length: 1) with { StaysInRoom = null },
            Label(8, sequence: 8, length: 6),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(new LabelRole(LabelKind.LineShort, AlongDirection.Negative), roles[0]);
        Assert.Equal(AlongDirection.Negative, roles[2].Preferred);
        Assert.Equal(AlongDirection.Positive, roles[3].Preferred);
        Assert.Equal(new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Negative), roles[7]);
    }

    [Fact]
    public void LoneShortRaisesTowardLongerNeighborNotRoomSide()
    {
        LayoutLabel[] chain =
        [
            Label(0, sequence: 0, length: 10),
            Label(1, sequence: 1, length: 1) with { RoomAlong = AlongDirection.Positive },
            Label(2, sequence: 2, length: 5),
            Label(3, sequence: 3, length: 10),
        ];
        Assert.Equal(AlongDirection.Negative, LabelClassifier.ClassifyLabels(chain)[1].Preferred);
    }

    [Theory]
    [InlineData(2999.999, true)]
    [InlineData(3000.0, true)]
    [InlineData(3000.001, true)]
    [InlineData(2999.6, true)]
    [InlineData(2999.4, false)]
    public void LineNeighborLengthIsComparedRoundedToMillimetre(double neighborMm, bool onLine)
    {
        double neighbor = RevitUtils.Helpers.UnitManager.MmToFoot(neighborMm);
        LabelRole[] edge = LabelClassifier.ClassifyLabels(
        [
            Label(0, sequence: 0, length: 0.1, width: 0.5),
            Label(1, sequence: 1, length: neighbor, width: 0.5),
            Label(2, sequence: 2, length: 0.1, width: 0.5),
            Label(3, sequence: 3, length: 0.1, width: 0.5),
        ]);
        LabelRole[] single = LabelClassifier.ClassifyLabels(
        [
            Label(0, sequence: 0, length: neighbor, width: 0.5),
            Label(1, sequence: 1, length: 0.1, width: 0.5),
            Label(2, sequence: 2, length: 1, width: 0.5),
        ]);

        Assert.True(edge[2].GroupEdge);
        Assert.Equal(onLine ? AlongDirection.Negative : AlongDirection.None, edge[2].LineDirections);
        Assert.Equal(onLine ? LabelKind.LineShort : LabelKind.RowShort, single[1].Kind);
    }

    private static LayoutLabel Label(int id, double length, double width = 3, int sequence = 0, double x = double.NaN) =>
        Label(id, chainId: 0, sequence, length, width, x);

    private static LayoutLabel Label(int id, int chainId, int sequence, double length, double width = 3, double x = double.NaN)
    {
        var origin = new LabelPoint(double.IsNaN(x) ? sequence : x, 0);
        return new LayoutLabel(id, chainId, sequence, length, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), width, 1);
    }
}

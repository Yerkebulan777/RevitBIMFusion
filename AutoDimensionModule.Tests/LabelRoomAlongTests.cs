using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelRoomAlongTests
{
    // Край цепочки с RoomAlong — к комнате, не слепое «наружу».
    [Fact]
    public void ChainEdgePrefersRoomAlongOverOutward()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0, 0) with { RoomAlong = AlongDirection.Positive },
            Fit(1, 1, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Positive, roles[0].AlongPreference);
        Assert.Equal(AlongDirection.Both, roles[0].Directions);
        Assert.Equal(LabelKind.LineShort, roles[0].Kind);
    }

    [Fact]
    public void RoomlessLonePrefersRoomAlongOverChainEnd()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 0),
            Short(1, 1, 5.35) with { StaysInRoom = null, RoomAlong = AlongDirection.Positive },
            Fit(2, 2, 18),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Positive, roles[1].AlongPreference);
    }

    // RoomAlong у края внутрь — колонка п.3 от геометрического края, предпочтение к комнате, столбик целый.
    [Fact]
    public void EdgeRoomAlongKeepsDenseStackTowardRoom()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 5),
            Short(1, 1, 10.35) with { CharCount = 3 },
            Short(2, 2, 11.05) with { CharCount = 3 },
            Short(3, 3, 11.8) with { CharCount = 3, RoomAlong = AlongDirection.Negative },
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Negative, roles[1].AlongPreference);
        Assert.Equal(AlongDirection.Negative, roles[2].AlongPreference);
        Assert.Equal(AlongDirection.Negative, roles[3].AlongPreference);
        Assert.Equal(LabelKind.RowShort, roles[1].Kind);
        Assert.Equal(LabelKind.RowShort, roles[2].Kind);
        Assert.True(roles[1].StackGroupId > 0);
        Assert.Equal(roles[1].StackGroupId, roles[2].StackGroupId);
        Assert.Equal(roles[2].StackGroupId, roles[3].StackGroupId);
    }

    // Стена шире MaxLineSteps=2; с RoomAlong на линии хватает RaisedAlongSteps — без ряда.
    [Fact]
    public void RoomAlongEdgeClearsWallOnTheLineTowardRoom()
    {
        LayoutLabel left = Short(0, 0, -0.35) with
        {
            RoomAlong = AlongDirection.Negative,
            StaysInRoom = point => point.X < -6,
        };
        LayoutLabel right = Short(1, 1, 0.35) with
        {
            RoomAlong = AlongDirection.Positive,
            StaysInRoom = point => point.X > 6,
        };
        var wall = LabelQuad.FromBox(new XyBox(-5, -0.6, 5, 0.6));
        LabelLayoutResult result = LabelBatchLayout.Run([left, right], [[wall], [wall]]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[0]!.Row);
        Assert.Equal(0, result.Placements[1]!.Row);
        Assert.True(result.Placements[0]!.AlongShift < 0);
        Assert.True(result.Placements[1]!.AlongShift > 0);
        Assert.True(result.Placements[0]!.Step > LabelLayoutConfig.MaxLineSteps);
        Assert.True(result.Placements[1]!.Step > LabelLayoutConfig.MaxLineSteps);
        Assert.Equal(0, result.Placements[0]!.OutOfRoom);
        Assert.Equal(0, result.Placements[1]!.OutOfRoom);
    }

    [Fact]
    public void ProbePrefersNegativeOnSameRing()
    {
        (string? home, AlongDirection along) = LabelRoomAlongProbe.TryNearest(
            new LabelPoint(0, 0),
            new LabelPoint(1, 0),
            stepFt: 1,
            maxFt: 3,
            point => Math.Abs(point.X) >= 1 - 1e-9 ? (point.X < 0 ? "L" : "R") : null);
        Assert.Equal("L", home);
        Assert.Equal(AlongDirection.Negative, along);
    }

    [Fact]
    public void ProbeFindsPositiveWhenOnlyPositiveHasRoom()
    {
        (string? home, AlongDirection along) = LabelRoomAlongProbe.TryNearest(
            new LabelPoint(0, 0),
            new LabelPoint(1, 0),
            stepFt: 1,
            maxFt: 3,
            point => point.X > 0.5 ? "R" : null);
        Assert.Equal("R", home);
        Assert.Equal(AlongDirection.Positive, along);
    }

    [Fact]
    public void ProbeRaisesMaxToStepWhenSettingsWouldSkipLoop()
    {
        (string? home, AlongDirection along) = LabelRoomAlongProbe.TryNearest(
            new LabelPoint(0, 0),
            new LabelPoint(1, 0),
            stepFt: 1.5,
            maxFt: 0.5,
            point => point.X < 0 ? "L" : null);
        Assert.Equal("L", home);
        Assert.Equal(AlongDirection.Negative, along);
    }

    [Fact]
    public void ProbeReturnsNoneBeyondMax()
    {
        (string? home, AlongDirection along) = LabelRoomAlongProbe.TryNearest(
            new LabelPoint(0, 0),
            new LabelPoint(1, 0),
            stepFt: 1,
            maxFt: 2,
            point => Math.Abs(point.X) >= 3 ? "far" : null);
        Assert.Null(home);
        Assert.Equal(AlongDirection.None, along);
    }

    private static LayoutLabel Short(int id, int sequence, double x) =>
        new(id, 0, sequence, 0.7, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c", CharCount: 3);

    private static LayoutLabel Fit(int id, int sequence, double x) =>
        new(id, 0, sequence, 10, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c");
}

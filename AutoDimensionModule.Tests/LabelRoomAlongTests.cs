using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;
using static AutoDimensionModule.Tests.LabelLayoutTestKit;

namespace AutoDimensionModule.Tests;

public sealed class LabelRoomAlongTests
{
    // Край цепочки — наружу, RoomAlong не разворачивает его к комнате.
    [Fact]
    public void ChainEdgeGoesOutwardDespiteRoomAlong()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0, 0) with { RoomAlong = AlongDirection.Positive },
            Fit(1, 1, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Negative, roles[0].AlongPreference);
        Assert.Equal(AlongDirection.Negative, roles[0].Directions);
        Assert.Equal(LabelKind.LineShort, roles[0].Kind);
    }

    // Сосед края остаётся в столбике вне помещения; край группы у Fit ищет отдельно.
    [Fact]
    public void ChainEdgeOutsideTheRoomTakesOutwardLineAndNeighbourStacksOverIt()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0, 0) with { StaysInRoom = RightRoom, RoomAlong = AlongDirection.Positive },
            Short(1, 1, 0.7) with { StaysInRoom = RightRoom, RoomAlong = AlongDirection.Positive },
            Short(2, 2, 1.4) with { StaysInRoom = RightRoom, RoomAlong = AlongDirection.Positive },
            Fit(3, 3, 6) with { StaysInRoom = RightRoom },
        ];
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.Placements[0]!.Row);
        Assert.True(result.Placements[0]!.AlongShift < 0);
        Assert.Equal(1, result.Placements[1]!.Row);
        Assert.Equal(result.Placements[0]!.Side, result.Placements[1]!.Side);
        Assert.Equal(result.Placements[0]!.AlongShift, result.Placements[1]!.AlongShift);
    }

    // Центр соседа в помещении — правила помещения как прежде: своё место в комнате раньше столбика снаружи.
    [Fact]
    public void NeighbourInsideTheRoomKeepsRoomFirstOverEdgeColumn()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0, 0) with { StaysInRoom = RightRoom, RoomAlong = AlongDirection.Positive },
            Short(1, 1, 0.7) with { StaysInRoom = RightRoom },
            Fit(2, 2, 6) with { StaysInRoom = RightRoom },
        ];
        LabelLayoutResult result = Run(chain);
        Assert.True(result.Placements[0]!.AlongShift < 0);
        Assert.Equal(0, result.Placements[1]!.OutOfRoom);
    }

    // Центры в помещении (RoomAlong нет), но сдвиг к краю выводит за комнату: столбик края сначала пробует сторону края, а не вглубь.
    [Fact]
    public void EdgeStackTriesEdgeSideBeforeTheRoom()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0, 1) with { StaysInRoom = RightRoom },
            Short(1, 1, 1.7) with { StaysInRoom = RightRoom },
            Short(2, 2, 2.4) with { StaysInRoom = RightRoom },
            Short(3, 3, 3.1) with { StaysInRoom = RightRoom },
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.True(roles[1].DirectionFirst);
        LabelCandidate first = LabelCandidates.Build(chain[1], roles[1])[0];
        Assert.True(first.AlongShift < 0);
        Assert.Equal(1, first.OutOfRoom);
    }

    // Внутренние половины группы между длинными идут к своим концам: помещение не разворачивает одну на другую («50 50» рядом).
    [Fact]
    public void InnerGroupHalvesKeepDirectionOverRoom()
    {
        // Комната кончается правее второй половины: место справа от неё вне помещения, слева — внутри.
        static bool LeftRoom(LabelPoint point) => point.X < 12.5;
        LayoutLabel[] chain =
        [
            Fit(0, 0, 0) with { StaysInRoom = LeftRoom },
            Short(1, 1, 10) with { StaysInRoom = LeftRoom },
            Short(2, 2, 10.7) with { StaysInRoom = LeftRoom, CharCount = 2 },
            Short(3, 3, 11.4) with { StaysInRoom = LeftRoom, CharCount = 2 },
            Short(4, 4, 12.1) with { StaysInRoom = LeftRoom },
            Fit(5, 5, 20) with { StaysInRoom = LeftRoom },
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Negative, roles[2].AlongPreference);
        Assert.Equal(AlongDirection.Positive, roles[3].AlongPreference);
        Assert.True(roles[2].DirectionOverRoom);
        Assert.True(roles[3].DirectionOverRoom);

        LabelLayoutResult result = Run(chain);
        AssertClear(result);
        Assert.True(result.Placements[2]!.AlongShift < 0);
        Assert.True(result.Placements[3]!.AlongShift > 0);
    }

    [Fact]
    public void RoomlessChainEdgeStackKeepsRoomOrderingFlagOff()
    {
        LayoutLabel[] chain = [Short(0, 0, 1), Short(1, 1, 1.7), Short(2, 2, 2.4), Short(3, 3, 3.1)];
        Assert.All(LabelClassifier.Classify(chain), role => Assert.False(role.DirectionFirst));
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

    // Край цепочки B вне помещения ставится раньше короткого цепочки A, хотя A раньше по ChainId: место наружу — за краем.
    [Fact]
    public void EdgeOutsideRoomTakesItsSlotBeforeShortsOfEarlierChains()
    {
        LayoutLabel[] labels =
        [
            Short(0, 0, 0) with { ChainKey = "a" },
            Short(1, 0, 0) with { ChainId = 1, ChainKey = "b", StaysInRoom = RightRoom, RoomAlong = AlongDirection.Positive },
            Fit(2, 1, 10) with { ChainId = 1, ChainKey = "b" },
        ];
        LabelLayoutResult result = Run(labels);
        Assert.Equal(0, result.Placements[1]!.Row);
        Assert.Equal(1, result.Placements[1]!.Step);
        Assert.True(result.Placements[1]!.AlongShift < 0);
    }

    // RoomAlong не разворачивает столбик; край группы у Fit в столбик не входит.
    [Fact]
    public void EdgeColumnGoesOutwardDespiteRoomAlong()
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
        Assert.Equal(AlongDirection.Positive, roles[2].AlongPreference);
        Assert.Equal(AlongDirection.Positive, roles[3].AlongPreference);
        Assert.Equal(LabelKind.RowShort, roles[1].Kind);
        Assert.Equal(LabelKind.RowShort, roles[2].Kind);
        Assert.Equal(0, roles[1].StackGroupId);
        Assert.True(roles[2].StackGroupId > 0);
        Assert.Equal(roles[2].StackGroupId, roles[3].StackGroupId);
    }

    // Широкую стену обходит расширенный поиск RoomAlong на линии — без перехода в ряд.
    [Fact]
    public void RoomAlongEdgeClearsWallOnTheLineTowardRoom()
    {
        LayoutLabel left = Short(0, 0, -0.35) with
        {
            RoomAlong = AlongDirection.Negative,
            StaysInRoom = point => point.X < -4.5,
        };
        LayoutLabel right = Short(1, 1, 0.35) with
        {
            RoomAlong = AlongDirection.Positive,
            StaysInRoom = point => point.X > 4.5,
        };
        var wall = LabelQuad.FromBox(new XyBox(-3.5, -0.6, 3.5, 0.6));
        LabelLayoutResult result = LabelBatchLayout.Run([left, right], [[wall], [wall]]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[0]!.Row);
        Assert.Equal(0, result.Placements[1]!.Row);
        Assert.True(result.Placements[0]!.AlongShift < 0);
        Assert.True(result.Placements[1]!.AlongShift > 0);
        Assert.True(result.Placements[0]!.Step > 0);
        Assert.True(result.Placements[1]!.Step > 0);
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

    private static bool RightRoom(LabelPoint point) => point.X > 0.5;

    private static LayoutLabel Short(int id, int sequence, double x) =>
        new(id, 0, sequence, 0.7, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c", CharCount: 3);

    private static LayoutLabel Fit(int id, int sequence, double x) =>
        new(id, 0, sequence, 10, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c");
}

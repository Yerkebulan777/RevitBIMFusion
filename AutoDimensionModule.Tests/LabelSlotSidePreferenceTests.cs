using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelSlotSidePreferenceTests
{
    // Своя сторона не важнее короткого сдвига: обратный ряд1 шаг1 раньше своего ряда1 шаг5.
    [Fact]
    public void NearOppositeSideBeatsFarOwnSide()
    {
        LayoutLabel label = RowShortLabel();
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        List<LabelCandidate> slots = [.. LabelCandidates.Build(label, role)];

        LabelCandidate ownFar = slots.First(c => c.Side > 0 && c.Row == 1 && c.Step == LabelLayoutConfig.MaxAlongSteps && c.AlongShift > 0);
        LabelCandidate oppositeNear = slots.First(c => c.Side < 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        Assert.True(LabelCandidates.ComparePreference(oppositeNear, ownFar) < 0);
        Assert.True(slots.IndexOf(oppositeNear) < slots.IndexOf(ownFar));
    }

    // На равном шаге своя сторона по-прежнему раньше обратной.
    [Fact]
    public void OwnSideStillBeatsOppositeAtSameStep()
    {
        LayoutLabel label = RowShortLabel();
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        IReadOnlyList<LabelCandidate> slots = LabelCandidates.Build(label, role);

        LabelCandidate own = slots.First(c => c.Side > 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        LabelCandidate opposite = slots.First(c => c.Side < 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        Assert.True(LabelCandidates.ComparePreference(own, opposite) < 0);
    }

    // Штатный текст стоит над линией: обратный ряд 1 физически ближе к линии, но своя сторона всё равно раньше.
    [Fact]
    public void OwnSideBeatsOppositeWhenDefaultTextSitsOffTheLine()
    {
        LayoutLabel label = RowShortLabel() with { DefaultPosition = new LabelPoint(0, 0.5) };
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        IReadOnlyList<LabelCandidate> slots = LabelCandidates.Build(label, role);

        LabelCandidate own = slots.First(c => c.Side > 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        LabelCandidate opposite = slots.First(c => c.Side < 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        Assert.True(LabelCandidates.ComparePreference(own, opposite) < 0);
    }

    // Дальний ряд на обратной не бьёт свой step 5 в ряду 1.
    [Fact]
    public void OwnFarStepBeatsOppositeNearStepInFartherRow()
    {
        LayoutLabel label = RowShortLabel();
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        IReadOnlyList<LabelCandidate> slots = LabelCandidates.Build(label, role);

        LabelCandidate ownFar = slots.First(c => c.Side > 0 && c.Row == 1 && c.Step == LabelLayoutConfig.MaxAlongSteps && c.AlongShift > 0);
        LabelCandidate oppositeHigh = slots.First(c => c.Side < 0 && c.Row == LabelLayoutConfig.MaxRows && c.Step == 1 && c.AlongShift > 0);
        Assert.True(LabelCandidates.ComparePreference(ownFar, oppositeHigh) < 0);
    }

    // Близкое место чуть вне помещения лучше самого дальнего шага внутри.
    [Fact]
    public void NearOutsideBeatsLastStepInside()
    {
        LayoutLabel label = RowShortLabel() with { StaysInRoom = point => Math.Abs(point.X) > 3 };
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        IReadOnlyList<LabelCandidate> slots = LabelCandidates.Build(label, role);

        LabelCandidate nearOutside = slots.First(c => c.Side > 0 && c.Row == 1 && c.Step == 2 && c.AlongShift > 0);
        LabelCandidate lastInside = slots.First(c => c.Side > 0 && c.Row == 1 && c.Step == LabelLayoutConfig.MaxAlongSteps && c.AlongShift > 0);
        Assert.Equal(1, nearOutside.OutOfRoom);
        Assert.Equal(0, lastInside.OutOfRoom);
        Assert.True(LabelCandidates.ComparePreference(nearOutside, lastInside) < 0);
    }

    // Помещение найдено пробой вдоль (центр сегмента вне него): направление важнее помещения. Центр в помещении: помещение важнее.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PreferredDirectionVersusRoom(bool segmentCenterOutsideRoom)
    {
        LayoutLabel label = RowShortLabel() with { StaysInRoom = point => point.X > 0, RoomAlong = segmentCenterOutsideRoom ? AlongDirection.Positive : AlongDirection.None };
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Negative);
        IReadOnlyList<LabelCandidate> slots = LabelCandidates.Build(label, role);

        LabelCandidate preferredOutside = slots.First(c => !c.IsLineFallback && c.Side > 0 && c.Row == 1 && c.Step == 1 && c.AlongShift < 0);
        LabelCandidate otherInside = slots.First(c => !c.IsLineFallback && c.Side > 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        Assert.Equal(1, preferredOutside.OutOfRoom);
        Assert.Equal(0, otherInside.OutOfRoom);
        Assert.Equal(preferredOutside.Reach, otherInside.Reach);
        Assert.Equal(segmentCenterOutsideRoom, LabelCandidates.ComparePreference(preferredOutside, otherInside) < 0);
    }

    // Проба помещения вдоль: центр сегмента или одного из двух соседей по цепочке в помещении.
    [Theory]
    [InlineData(new[] { false, false, false }, 1, false)]
    [InlineData(new[] { true, false, false }, 1, true)]
    [InlineData(new[] { false, false, true }, 1, true)]
    [InlineData(new[] { true, false, false }, 2, false)]
    [InlineData(new[] { false, true, false }, 0, true)]
    public void RoomNearbyChecksSegmentAndChainNeighbours(bool[] inRoom, int sequence, bool expected)
    {
        Assert.Equal(expected, LabelRoomAlongProbe.RoomNearby(inRoom, [0, 1, 2], sequence));
    }

    // Одиночный размер — цепочка из одного сегмента: то же правило, соседей нет.
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void SingleSegmentChainFollowsTheSameNeighbourRule(bool inRoom, bool expected)
    {
        Assert.Equal(expected, LabelRoomAlongProbe.RoomNearby([inRoom], [0], 0));
    }

    // Плотные у края вне помещения — к краю (столбик), а не от центра цепочки.
    [Fact]
    public void RoomlessDensePairAtChainStartStacksTowardTheEdge()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0.0, 0) with { StaysInRoom = null },
            Short(1, 0.7, 1) with { StaysInRoom = null },
            Short(2, 1.4, 2) with { StaysInRoom = null },
            Fit(3, 5.0, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Negative, roles[0].AlongPreference);
        Assert.Equal(AlongDirection.Negative, roles[1].AlongPreference);
        Assert.True(roles[0].StackGroupId > 0);
        Assert.Equal(roles[0].StackGroupId, roles[1].StackGroupId);
        Assert.Equal(AlongDirection.Positive, roles[2].AlongPreference);
        Assert.Equal(LabelKind.RowShort, roles[2].Kind);
        Assert.Equal(0, roles[2].StackGroupId);
    }

    private static LayoutLabel RowShortLabel() =>
        new(0, 0, 0, 0.7, new LabelPoint(0, 0), new LabelPoint(0, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c", CharCount: 2);

    private static LayoutLabel Short(int id, double x, int sequence) =>
        new(id, 0, sequence, 0.7, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c", CharCount: 2);

    private static LayoutLabel Fit(int id, double x, double length) =>
        new(id, 0, id, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c", CharCount: 0);
}

using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelSlotSidePreferenceTests
{
    [Fact]
    public void ColumnGoesBeforeOwnRaisedSlotsOnlyInShiftDirection()
    {
        LayoutLabel label = RowShortLabel();
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        List<LabelCandidate> own = [.. LabelCandidates.BuildCandidates(label, role)];
        LabelCandidate locked = own.First(c => c.Side > 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        LabelCandidate toward = LabelCandidates.CreateColumnCandidate(label, locked, 2);
        LabelCandidate against = LabelCandidates.CreateColumnCandidate(label, locked with { AlongShift = -locked.AlongShift }, 2);

        List<LabelCandidate> order = [.. LabelBatchLayout.PrioritizeInRoomCandidates([against, toward], own, AlongDirection.Positive)];

        Assert.Equal(toward, order[0]);
        Assert.True(order.IndexOf(against) > order.IndexOf(locked));
    }

    [Fact]
    public void PreferredDirectionRowsComeBeforeReverseDirectionAndNextRow()
    {
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        IReadOnlyList<LabelCandidate> slots = LabelCandidates.BuildCandidates(RowShortLabel(), role);
        int Index(int row, bool preferred) => slots.ToList().FindIndex(c => c.Row == row && c.Step == 1 && c.Side > 0 && (c.AlongShift > 0) == preferred);

        // Row by row: each row preferred direction first, then the reverse one.
        Assert.True(Index(1, preferred: true) < Index(1, preferred: false));
        Assert.True(Index(1, preferred: false) < Index(2, preferred: true));
        Assert.True(Index(2, preferred: false) < Index(3, preferred: true));
    }

    [Fact]
    public void OppositeSideComesAfterAllOwnSideRows()
    {
        LayoutLabel label = RowShortLabel();
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        List<LabelCandidate> slots = [.. LabelCandidates.BuildCandidates(label, role)];

        LabelCandidate ownFar = slots.First(c => c.Side > 0 && c.Row == LabelLayoutConfig.MaxStandaloneRows && c.Step == LabelLayoutConfig.MaxAlongSteps && c.AlongShift < 0);
        LabelCandidate oppositeNear = slots.First(c => c.Side < 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        Assert.True(LabelCandidates.ComparePreference(ownFar, oppositeNear) < 0);
        Assert.True(slots.IndexOf(ownFar) < slots.IndexOf(oppositeNear));
    }

    [Fact]
    public void OwnSideStillBeatsOppositeAtSameStep()
    {
        LayoutLabel label = RowShortLabel();
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        IReadOnlyList<LabelCandidate> slots = LabelCandidates.BuildCandidates(label, role);

        LabelCandidate own = slots.First(c => c.Side > 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        LabelCandidate opposite = slots.First(c => c.Side < 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        Assert.True(LabelCandidates.ComparePreference(own, opposite) < 0);
    }

    [Fact]
    public void OwnSideBeatsOppositeWhenDefaultTextSitsOffTheLine()
    {
        LayoutLabel label = RowShortLabel() with { DefaultPosition = new LabelPoint(0, 0.5) };
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        IReadOnlyList<LabelCandidate> slots = LabelCandidates.BuildCandidates(label, role);

        LabelCandidate own = slots.First(c => c.Side > 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        LabelCandidate opposite = slots.First(c => c.Side < 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        Assert.True(LabelCandidates.ComparePreference(own, opposite) < 0);
    }

    [Fact]
    public void OwnFarStepBeatsOppositeLastRowInFartherRing()
    {
        LayoutLabel label = RowShortLabel();
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        IReadOnlyList<LabelCandidate> slots = LabelCandidates.BuildCandidates(label, role);

        LabelCandidate ownFar = slots.First(c => c.Side > 0 && c.Row == 1 && c.Step == LabelLayoutConfig.MaxAlongSteps && c.AlongShift > 0);
        LabelCandidate oppositeHigh = slots.First(c => c.Side < 0 && c.Row == LabelLayoutConfig.MaxStandaloneRows && c.Step == LabelLayoutConfig.MaxAlongSteps - 1 && c.AlongShift > 0);
        Assert.True(LabelCandidates.ComparePreference(ownFar, oppositeHigh) < 0);
    }

    [Fact]
    public void NearOutsideBeatsLastStepInside()
    {
        LayoutLabel label = RowShortLabel() with { StaysInRoom = point => Math.Abs(point.X) > 2.75 };
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        IReadOnlyList<LabelCandidate> slots = LabelCandidates.BuildCandidates(label, role);

        LabelCandidate nearOutside = slots.First(c => c.Side > 0 && c.Row == 1 && c.Step == 2 && c.AlongShift > 0);
        LabelCandidate lastInside = slots.First(c => c.Side > 0 && c.Row == 1 && c.Step == LabelLayoutConfig.MaxAlongSteps && c.AlongShift > 0);
        Assert.Equal(1, nearOutside.OutOfRoom);
        Assert.Equal(0, lastInside.OutOfRoom);
        Assert.True(LabelCandidates.ComparePreference(nearOutside, lastInside) < 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PreferredDirectionVersusRoom(bool segmentCenterOutsideRoom)
    {
        LayoutLabel label = RowShortLabel() with { StaysInRoom = point => point.X > 0, RoomAlong = segmentCenterOutsideRoom ? AlongDirection.Positive : AlongDirection.None };
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Negative);
        IReadOnlyList<LabelCandidate> slots = LabelCandidates.BuildCandidates(label, role);

        LabelCandidate preferredOutside = slots.First(c => !c.IsLineFallback && c.Side > 0 && c.Row == 1 && c.Step == 1 && c.AlongShift < 0);
        LabelCandidate otherInside = slots.First(c => !c.IsLineFallback && c.Side > 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        Assert.Equal(1, preferredOutside.OutOfRoom);
        Assert.Equal(0, otherInside.OutOfRoom);
        Assert.Equal(preferredOutside.Reach, otherInside.Reach);
        // The shift direction always outranks the room: the reverse across shift comes last.
        Assert.True(LabelCandidates.ComparePreference(preferredOutside, otherInside) < 0);
    }

    [Theory]
    [InlineData(new[] { false, false, false }, 1, false)]
    [InlineData(new[] { true, false, false }, 1, true)]
    [InlineData(new[] { false, false, true }, 1, true)]
    [InlineData(new[] { true, false, false }, 2, false)]
    [InlineData(new[] { false, true, false }, 0, true)]
    public void RoomNearbyChecksSegmentAndChainNeighbours(bool[] inRoom, int sequence, bool expected)
    {
        Assert.Equal(expected, LabelRoomAlongProbe.IsRoomNearby(inRoom, [0, 1, 2], sequence));
    }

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
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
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

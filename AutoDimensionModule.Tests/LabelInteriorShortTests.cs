using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;
using static AutoDimensionModule.Tests.LabelLayoutTestKit;

namespace AutoDimensionModule.Tests;

public sealed class LabelInteriorShortTests
{
    [Theory]
    [InlineData(800, 1230, false)]
    [InlineData(800, 1230, true)]
    [InlineData(2999, 1230, false)]
    [InlineData(1230, 2999, false)]
    public void InteriorShortBelowNeighborThresholdUsesFirstRaisedRow(double beforeMm, double afterMm, bool roomless)
    {
        LayoutLabel[] chain = Chain(beforeMm, afterMm);
        if (roomless)
        {
            chain[1] = chain[1] with { StaysInRoom = null };
        }

        LabelLayoutResult result = Run(chain);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.Equal(1, chosen.Row);
        Assert.Equal(1, chosen.Step);
        Assert.Equal(293.75, Math.Abs(UnitManager.FootToMm(chosen.AlongShift)), 6);
        AssertClear(result);
    }

    [Theory]
    [InlineData(3000, 1230, false)]
    [InlineData(1230, 3000, true)]
    [InlineData(4000, 3000, false)]
    [InlineData(3000, 4000, true)]
    [InlineData(3001, 3000, false)]
    [InlineData(3000, 3001, true)]
    public void InteriorShortOnLineMovesOnlyTowardTheLargerNeighbor(double beforeMm, double afterMm, bool towardPositive)
    {
        LayoutLabel[] chain = Chain(beforeMm, afterMm);
        LabelRole role = LabelClassifier.ClassifyLabels(chain)[1];
        LabelCandidate[] onLine = [.. LabelCandidates.BuildCandidates(chain[1], role).Where(candidate => candidate.Row == 0)];

        Assert.NotEmpty(onLine);
        Assert.All(onLine, candidate => Assert.Equal(towardPositive, candidate.AlongShift > 0));
        LabelLayoutResult result = Run(chain);
        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.Equal(0, chosen.Row);
        Assert.Equal(towardPositive, chosen.AlongShift > 0);
        AssertClear(result);
    }

    [Theory]
    [InlineData(4000, 3000, true)]
    [InlineData(3000, 4000, false)]
    public void InteriorShortRoomProbeDoesNotReverseLineDirection(double beforeMm, double afterMm, bool roomTowardPositive)
    {
        LayoutLabel[] chain = Chain(beforeMm, afterMm);
        chain[1] = chain[1] with
        {
            StaysInRoom = null,
            RoomAlong = roomTowardPositive ? AlongDirection.Positive : AlongDirection.Negative,
        };
        LabelRole role = LabelClassifier.ClassifyLabels(chain)[1];
        LabelCandidate[] onLine = [.. LabelCandidates.BuildCandidates(chain[1], role).Where(candidate => candidate.Row == 0)];

        Assert.NotEmpty(onLine);
        Assert.All(onLine, candidate => Assert.Equal(!roomTowardPositive, candidate.AlongShift > 0));
    }

    [Fact]
    public void BlockedNearLineSlotsKeepSearchingTowardTheLargerNeighbor()
    {
        LayoutLabel[] chain = Chain(4000, 3000);
        LayoutLabel middle = chain[1];
        XyBox staff = LabelCandidates.CreateDefaultCandidate(middle).Box;
        var blocked = new XyBox(-1.25 * middle.Width, staff.MinY, -0.75 * middle.Width, staff.MaxY);
        IReadOnlyList<LabelQuad> empty = [];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, [empty, [LabelQuad.FromBox(blocked)], empty]);

        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.Equal(0, chosen.Row);
        Assert.Equal(4, chosen.Step);
        Assert.True(chosen.AlongShift < 0);
    }

    [Fact]
    public void BlockedLargerNeighborSideUsesRowsInsteadOfOppositeLine()
    {
        LayoutLabel[] chain = Chain(4000, 3000);
        LayoutLabel middle = chain[1];
        XyBox staff = LabelCandidates.CreateDefaultCandidate(middle).Box;
        var blocked = new XyBox(-7 * middle.Width, staff.MinY, -0.5 * middle.Width, staff.MaxY);
        IReadOnlyList<LabelQuad> empty = [];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, [empty, [LabelQuad.FromBox(blocked)], empty]);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.True(chosen.Row >= 1);
        AssertClear(result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockedLargerNeighborSideKeepsOppositeRaisedSlots(bool largerOnRight)
    {
        LayoutLabel[] chain = largerOnRight ? Chain(3000, 4000) : Chain(4000, 3000);
        double direction = largerOnRight ? 1 : -1;
        double nearX = UnitManager.MmToFoot(150);
        double farX = UnitManager.MmToFoot(1700);
        double bottomY = UnitManager.MmToFoot(-100);
        double topY = UnitManager.MmToFoot(3000);
        double lineTopY = UnitManager.MmToFoot(200);
        double largerMinX = direction > 0 ? nearX : -farX;
        double largerMaxX = direction > 0 ? farX : -nearX;
        double smallerMinX = direction > 0 ? -farX : nearX;
        double smallerMaxX = direction > 0 ? -nearX : farX;
        LabelQuad[] obstacles =
        [
            LabelQuad.FromBox(new XyBox(largerMinX, bottomY, largerMaxX, topY)),
            LabelQuad.FromBox(new XyBox(smallerMinX, bottomY, smallerMaxX, lineTopY)),
            LabelQuad.FromBox(new XyBox(-farX, -topY, farX, bottomY)),
        ];
        IReadOnlyList<LabelQuad> empty = [];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, [empty, obstacles, empty]);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.Equal(1, chosen.Row);
        Assert.Equal(1, chosen.Side);
        Assert.Equal(-direction * 293.75, UnitManager.FootToMm(chosen.AlongShift), 6);
        Assert.All(obstacles, obstacle => Assert.False(obstacle.Intersects(chosen.Frame)));
        AssertClear(result);
    }

    private static LayoutLabel[] Chain(double beforeMm, double afterMm)
    {
        double[] lengthsMm = [beforeMm, 50, afterMm];
        double[] widthsMm = [beforeMm < 1000 ? 451 : 598, 305, afterMm < 1000 ? 451 : 598];
        int[] chars = [beforeMm < 1000 ? 3 : 4, 2, afterMm < 1000 ? 3 : 4];
        var chain = new LayoutLabel[3];
        double startMm = -beforeMm - 25;
        for (int i = 0; i < chain.Length; i++)
        {
            var center = new LabelPoint(UnitManager.MmToFoot(startMm + (lengthsMm[i] * 0.5)), 0);
            chain[i] = new LayoutLabel(i, 7007305, i, UnitManager.MmToFoot(lengthsMm[i]), center, center,
                new LabelPoint(1, 0), new LabelPoint(0, 1), UnitManager.MmToFoot(widthsMm[i]), UnitManager.MmToFoot(235), CharCount: chars[i]);
            startMm += lengthsMm[i];
        }

        return chain;
    }
}

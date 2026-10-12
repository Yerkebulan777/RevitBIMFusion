using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;
using static AutoDimensionModule.Tests.LabelLayoutTestKit;

namespace AutoDimensionModule.Tests;

public sealed class LabelShortGroupEdgeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GroupEdgeNextToLongStaysOnTheLineAwayFromTheGroup(bool mirrored)
    {
        LayoutLabel[] chain = Chain(mirrored);
        int edgeIndex = mirrored ? 1 : 2;

        LabelLayoutResult result = Run(chain);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate edge = Assert.IsType<LabelCandidate>(result.Placements[edgeIndex]);
        Assert.Equal(!mirrored, edge.AlongShift > 0);
        Assert.Equal(0, edge.Row);
        AssertClear(result);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public void GroupEdgeLineDirectionDoesNotDependOnCharsOrRoomProbe(bool mirrored, int charCount)
    {
        LayoutLabel[] chain = [.. Chain(mirrored).Select(label => label with
        {
            CharCount = charCount,
            StaysInRoom = null,
            RoomAlong = mirrored ? AlongDirection.Positive : AlongDirection.Negative,
        })];
        int edgeIndex = mirrored ? 1 : 2;
        LabelRole role = LabelClassifier.Classify(chain)[edgeIndex];
        LabelCandidate[] onLine = [.. LabelCandidates.Build(chain[edgeIndex], role).Where(candidate => candidate.Row == 0)];

        Assert.Equal(LabelKind.LineShort, role.Kind);
        Assert.Equal(0, role.StackGroupId);
        Assert.NotEmpty(onLine);
        Assert.All(onLine, candidate => Assert.Equal(!mirrored, candidate.AlongShift > 0));
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[edgeIndex]!.Row);
        Assert.Equal(!mirrored, result.Placements[edgeIndex]!.AlongShift > 0);
        AssertClear(result);
    }

    [Fact]
    public void BothEdgesOfAGroupBetweenLongsUseTheLineOutward()
    {
        LayoutLabel[] original = Chain(false);
        var center = new LabelPoint(UnitManager.MmToFoot(-3275), 0);
        LayoutLabel before = original[^1] with { Id = 10, Sequence = -1, Origin = center, DefaultPosition = center };
        LayoutLabel[] chain = [before, .. original];

        LabelLayoutResult result = Run(chain);

        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[1]!.Row);
        Assert.True(result.Placements[1]!.AlongShift < 0);
        Assert.Equal(0, result.Placements[3]!.Row);
        Assert.True(result.Placements[3]!.AlongShift > 0);
        AssertClear(result);
    }

    [Fact]
    public void GroupEdgeDoesNotRequireTheSingletonNeighborThreshold()
    {
        LayoutLabel[] chain = Chain(false);
        var center = new LabelPoint(UnitManager.MmToFoot(1705), 0);
        chain[^1] = chain[^1] with { Length = UnitManager.MmToFoot(2000), Origin = center, DefaultPosition = center };

        LabelLayoutResult result = Run(chain);

        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[2]!.Row);
        Assert.True(result.Placements[2]!.AlongShift > 0);
        AssertClear(result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockedOutwardLineUsesRowsInsteadOfTheLineTowardTheGroup(bool mirrored)
    {
        LayoutLabel[] chain = Chain(mirrored);
        int edgeIndex = mirrored ? 1 : 2;
        AlongDirection outward = mirrored ? AlongDirection.Negative : AlongDirection.Positive;
        var role = new LabelRole(LabelKind.LineShort, AlongDirection.Both, outward) { LineDirections = outward };
        LabelQuad[] blocks = [.. LabelCandidates.Build(chain[edgeIndex], role)
            .Where(candidate => candidate.Row == 0).Select(candidate => candidate.Frame)];
        IReadOnlyList<LabelQuad> empty = [];
        IReadOnlyList<LabelQuad>[] obstacles = [.. Enumerable.Repeat(empty, chain.Length)];
        obstacles[edgeIndex] = blocks;

        LabelLayoutResult result = LabelBatchLayout.Run(chain, obstacles);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate edge = Assert.IsType<LabelCandidate>(result.Placements[edgeIndex]);
        Assert.True(edge.Row >= 1);
        Assert.All(blocks, block => Assert.False(block.Intersects(edge.Frame)));
        AssertClear(result);
    }

    private static LayoutLabel[] Chain(bool mirrored)
    {
        double[] lengthsMm = mirrored ? [6550, 325, 250, 130] : [130, 250, 325, 6550];
        var labels = new LayoutLabel[lengthsMm.Length];
        double startMm = 0;
        for (int i = 0; i < labels.Length; i++)
        {
            bool fit = lengthsMm[i] == 6550;
            var center = new LabelPoint(UnitManager.MmToFoot(startMm + (lengthsMm[i] * 0.5)), 0);
            double length = UnitManager.MmToFoot(lengthsMm[i]);
            double width = UnitManager.MmToFoot(fit ? 598 : 451);
            double height = UnitManager.MmToFoot(235);
            labels[i] = new LayoutLabel(i, 7010140, i, length, center, center,
                new LabelPoint(1, 0), new LabelPoint(0, 1), width, height, CharCount: fit ? 4 : 3);
            startMm += lengthsMm[i];
        }

        return labels;
    }
}

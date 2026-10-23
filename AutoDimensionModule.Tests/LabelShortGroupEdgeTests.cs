using AutoDimensionModule.Services;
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
    public void GroupEdgeUsesARowBeforeTheFreeLine(bool mirrored)
    {
        LayoutLabel[] chain = Chain(mirrored);
        int edgeIndex = mirrored ? 1 : 2;

        LabelLayoutResult result = Run(chain);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate edge = Assert.IsType<LabelCandidate>(result.Placements[edgeIndex]);
        Assert.Equal(!mirrored, edge.AlongShift > 0);
        Assert.Equal(1, edge.Row);
        AssertClear(result);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public void GroupEdgeFallbackDirectionDoesNotDependOnCharsOrRoomProbe(bool mirrored, int charCount)
    {
        LayoutLabel[] chain = [.. Chain(mirrored).Select(label => label with
        {
            CharCount = charCount,
            StaysInRoom = null,
            RoomAlong = mirrored ? AlongDirection.Positive : AlongDirection.Negative,
        })];
        int edgeIndex = mirrored ? 1 : 2;
        LabelRole role = LabelClassifier.ClassifyLabels(chain)[edgeIndex];
        LabelCandidate[] onLine = [.. LabelCandidates.BuildCandidates(chain[edgeIndex], role).Where(candidate => candidate.Row == 0)];

        Assert.Equal(0, role.StackGroupId);
        Assert.NotEmpty(onLine);
        Assert.All(onLine, candidate => Assert.Equal(!mirrored, candidate.AlongShift > 0));
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(1, result.Placements[edgeIndex]!.Row);
        Assert.Equal(!mirrored, result.Placements[edgeIndex]!.AlongShift > 0);
        AssertClear(result);
    }

    [Fact]
    public void BothEdgesOfAGroupBetweenLongsUseRowsFirst()
    {
        LayoutLabel[] original = Chain(false);
        var center = new LabelPoint(UnitManager.MmToFoot(-3275), 0);
        LayoutLabel before = original[^1] with { Id = 10, Sequence = -1, Origin = center, DefaultPosition = center };
        LayoutLabel[] chain = [before, .. original];

        LabelLayoutResult result = Run(chain);

        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(1, result.Placements[1]!.Row);
        Assert.True(result.Placements[1]!.AlongShift < 0);
        Assert.Equal(1, result.Placements[3]!.Row);
        Assert.True(result.Placements[3]!.AlongShift > 0);
        AssertClear(result);
    }

    [Theory]
    [InlineData(false, 450, false)]
    [InlineData(true, 450, false)]
    [InlineData(false, 2000, false)]
    [InlineData(true, 2000, false)]
    [InlineData(false, 2999, false)]
    [InlineData(true, 2999, false)]
    [InlineData(false, 3000, true)]
    [InlineData(true, 3000, true)]
    [InlineData(false, 3001, true)]
    [InlineData(true, 3001, true)]
    public void BlockedRowsAllowLineFallbackOnlyAtTheNeighborThreshold(bool mirrored, double neighborMm, bool allowsLine)
    {
        LayoutLabel[] chain = Chain(mirrored, neighborMm);
        int edgeIndex = mirrored ? 1 : 2;
        LabelRole role = LabelClassifier.ClassifyLabels(chain)[edgeIndex];
        LabelCandidate[] candidates = [.. LabelCandidates.BuildCandidates(chain[edgeIndex], role)];
        Assert.Equal(allowsLine, candidates.Any(candidate => candidate.Row == 0));
        LabelQuad[] blocks = [.. candidates.Where(candidate => candidate.Row > 0).Select(candidate => candidate.Frame)];

        LabelLayoutResult result = WithEdgeObstacles(chain, edgeIndex, blocks);

        if (allowsLine)
        {
            Assert.Equal(0, result.UnresolvedCount);
            LabelCandidate edge = Assert.IsType<LabelCandidate>(result.Placements[edgeIndex]);
            Assert.Equal(0, edge.Row);
            Assert.Equal(!mirrored, edge.AlongShift > 0);
            AssertClear(result);
        }
        else
        {
            Assert.Equal(1, result.UnresolvedCount);
            Assert.Null(result.Placements[edgeIndex]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OutsideRoomRowStillPrecedesInsideRoomLineFallback(bool mirrored)
    {
        LayoutLabel[] chain = Chain(mirrored);
        int edgeIndex = mirrored ? 1 : 2;
        double height = chain[edgeIndex].Height;
        chain[edgeIndex] = chain[edgeIndex] with { StaysInRoom = point => Math.Abs(point.Y) < height };

        LabelLayoutResult result = Run(chain);

        LabelCandidate edge = Assert.IsType<LabelCandidate>(result.Placements[edgeIndex]);
        Assert.Equal(1, edge.Row);
        Assert.Equal(1, edge.OutOfRoom);
        AssertClear(result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LineFallbackCannotJumpPastTheNeighborText(bool mirrored)
    {
        LayoutLabel[] chain = Chain(mirrored, 3000);
        int edgeIndex = mirrored ? 1 : 2;
        int neighborIndex = mirrored ? 0 : 3;
        chain[edgeIndex] = chain[edgeIndex] with { Height = UnitManager.MmToFoot(500) };
        double direction = mirrored ? -1 : 1;
        LabelCandidate neighbor = LabelCandidates.CreateDefaultCandidate(chain[neighborIndex]);
        LabelRole role = LabelClassifier.ClassifyLabels(chain)[edgeIndex];
        LabelQuad[] blocks = [.. LabelCandidates.BuildCandidates(chain[edgeIndex], role)
            .Where(candidate => candidate.Row > 0 || (candidate.Frame.Center - neighbor.Frame.Center).Dot(chain[edgeIndex].Along) * direction <= 0)
            .Select(candidate => candidate.Frame)];

        LabelLayoutResult result = WithEdgeObstacles(chain, edgeIndex, blocks);

        Assert.Equal(1, result.UnresolvedCount);
        Assert.Null(result.Placements[edgeIndex]);
    }

    [Fact]
    public void Logged250Before450UsesARowInsteadOfMovingPast450()
    {
        LayoutLabel[] chain = MakeChain([100, 250, 50, 250, 5365, 260, 250, 450, 2080]);

        LabelLayoutResult result = Run(chain);

        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[6]!.Row > 0);
        Assert.Equal(0, result.Placements[7]!.Row);
        Assert.Equal(0, result.Placements[7]!.AlongShift);
        AssertClear(result);
    }

    private static LabelLayoutResult WithEdgeObstacles(LayoutLabel[] chain, int edgeIndex, LabelQuad[] blocks)
    {
        IReadOnlyList<LabelQuad> empty = [];
        IReadOnlyList<LabelQuad>[] obstacles = [.. Enumerable.Repeat(empty, chain.Length)];
        obstacles[edgeIndex] = blocks;
        return LabelBatchLayout.ArrangeLabels(chain, obstacles);
    }

    private static LayoutLabel[] Chain(bool mirrored, double neighborMm = 6550) =>
        MakeChain(mirrored ? [neighborMm, 325, 250, 130] : [130, 250, 325, neighborMm]);

    private static LayoutLabel[] MakeChain(double[] lengthsMm)
    {
        var labels = new LayoutLabel[lengthsMm.Length];
        double startMm = 0;
        for (int i = 0; i < labels.Length; i++)
        {
            int chars = lengthsMm[i] < 100 ? 2 : lengthsMm[i] < 1000 ? 3 : 4;
            var center = new LabelPoint(UnitManager.MmToFoot(startMm + (lengthsMm[i] * 0.5)), 0);
            double length = UnitManager.MmToFoot(lengthsMm[i]);
            double width = UnitManager.MmToFoot(chars == 2 ? 300 : chars == 3 ? 446 : 593);
            double height = UnitManager.MmToFoot(291.333333333333);
            labels[i] = new LayoutLabel(i, 7010398, i, length, center, center,
                new LabelPoint(1, 0), new LabelPoint(0, 1), width, height, CharCount: chars);
            startMm += lengthsMm[i];
        }

        return labels;
    }
}

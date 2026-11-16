using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;
using static AutoDimensionModule.Tests.LabelLayoutTestKit;

namespace AutoDimensionModule.Tests;

public sealed class LabelLayoutAuditTests
{
    [Fact]
    public void FitSlidesAlongWhenObstacleCoversDefault()
    {
        LayoutLabel label = Fit(0, 0, 10.5);
        LabelCandidate staff = LabelCandidates.CreateDefaultCandidate(label);
        XyBox staffInterior = new(staff.Box.MinX + 0.2, staff.Box.MinY + 0.2, staff.Box.MaxX - 0.2, staff.Box.MaxY - 0.2);
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([label], [[LabelQuad.FromBox(staffInterior)]]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.NotEqual(staff.CandidateKey, result.Placements[0]!.CandidateKey);
        Assert.True(result.Placements[0]!.HasLeader);
        Assert.Equal(0, result.Placements[0]!.Row);
        Assert.False(result.Placements[0]!.Frame.Intersects(LabelQuad.FromBox(staffInterior)));
    }

    [Fact]
    public void InputPermutationKeepsCandidateKeys()
    {
        LayoutLabel[] forward = [Fit(0, 0), Short(1, 0.7, 1), Short(2, 1.4, 2)];
        LayoutLabel[] reverse = [forward[2], forward[1], forward[0]];
        Assert.Equal(Keys(Run(forward)), Keys(Run(reverse)));
    }

    [Fact]
    public void HorizontalAndVerticalChainsStayFeasible()
    {
        LayoutLabel vertical = Short(1, 0, 0) with
        {
            Along = new LabelPoint(0, 1),
            Normal = new LabelPoint(-1, 0),
            ChainId = 1,
            ChainKey = "v"
        };
        LabelLayoutResult result = Run([Short(0, 0, 0), vertical]);
        Assert.Equal(0, result.UnresolvedCount);
        AssertClear(result);
    }

    [Fact]
    public void LineShortHasBothAlongDirections()
    {
        LayoutLabel label = Short(0, 0, 0);
        IReadOnlyList<LabelCandidate> pool = LabelCandidates.BuildCandidates(label, new LabelRole(LabelKind.ChainEndShort, AlongDirection.Both));
        Assert.Contains(pool, candidate => candidate.AlongShift < 0 && candidate.Row == 0);
        Assert.Contains(pool, candidate => candidate.AlongShift > 0 && candidate.Row == 0);
        Assert.Contains(pool, candidate => candidate.Row >= 1 && candidate.Side > 0);
        Assert.Contains(pool, candidate => candidate.Row >= 1 && candidate.Side < 0);
        Assert.Contains(LabelCandidates.BuildCandidates(label, new LabelRole(LabelKind.RowShort, AlongDirection.None)), candidate => candidate.Side < 0);
    }

    [Fact]
    public void ChainEndTerminalAddsOppositeRaisedLikeInner()
    {
        LayoutLabel label = Short(0, 0, 0);
        IReadOnlyList<LabelCandidate> pool = LabelCandidates.BuildCandidates(label, new LabelRole(LabelKind.ChainEndShort, AlongDirection.Positive));
        Assert.Contains(pool, candidate => candidate.Row == 0 && candidate.Side > 0 && candidate.AlongShift > 0);
        Assert.Contains(pool, candidate => candidate.Row >= 1 && candidate.Side > 0);
        Assert.Contains(pool, candidate => candidate.Row >= 1 && candidate.Side < 0 && candidate.AlongShift < 0);
        Assert.Contains(pool, candidate => candidate.Row >= 1 && candidate.Side < 0 && candidate.AlongShift > 0);
        Assert.DoesNotContain(pool, candidate => candidate.Side < 0 && candidate.Row == 0);
    }

    [Fact]
    public void ObstacleBlockedHasExplicitReason()
    {
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([Short(0, 0, 0)], [[LabelQuad.FromBox(new XyBox(-1000, -1000, 1000, 1000))]]);
        Assert.Equal(1, result.UnresolvedCount);
        Assert.Equal(LabelRejectReason.ObstacleBlocked, Assert.Single(result.Plans).RejectReason);
    }

    [Fact]
    public void LabelsCrowdedOutByTextHaveTextReason()
    {
        LayoutLabel[] labels = [.. Enumerable.Range(0, 60).Select(static i => Short(i, 0, i))];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, [.. labels.Select(static _ => (IReadOnlyList<LabelQuad>)[])]);
        Assert.True(result.UnresolvedCount > 0);
        Assert.Equal(LabelRejectReason.TextBlocked, Assert.Single(result.Plans, static plan => plan.RejectReason != LabelRejectReason.None).RejectReason);
        Assert.Equal(0, result.Traces!.Sum(static trace => trace.ByOtherChain));
    }

    [Fact]
    public void UnresolvedAbortStopsLayoutOnlyAboveTheLimit()
    {
        LayoutLabel[] labels = [.. Enumerable.Range(0, 60).Select(static i => Short(i, 0, i))];
        IReadOnlyList<LabelQuad>[] obstacles = [.. labels.Select(static _ => (IReadOnlyList<LabelQuad>)[])];
        LabelLayoutResult full = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        LabelLayoutResult aborted = LabelBatchLayout.ArrangeLabels(labels, obstacles, abortUnresolved: 0);
        LabelLayoutResult within = LabelBatchLayout.ArrangeLabels(labels, obstacles, abortUnresolved: full.UnresolvedCount);
        Assert.True(aborted.Truncated);
        Assert.InRange(aborted.UnresolvedCount, 1, full.UnresolvedCount);
        Assert.False(within.Truncated);
        Assert.Equal(full.UnresolvedCount, within.UnresolvedCount);
        // Усечённая раскладка не отдаёт наружу частичный результат: им нельзя пользоваться.
        Assert.Empty(aborted.Placements);
        Assert.Empty(aborted.Plans);
    }

    [Fact]
    public void TextRejectsCountBlockersFromOtherChains()
    {
        LayoutLabel[] labels = [.. Enumerable.Range(0, 60).Select(static i => Short(i, 0, i) with { ChainId = i % 2 })];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, [.. labels.Select(static _ => (IReadOnlyList<LabelQuad>)[])]);
        int other = result.Traces!.Sum(static trace => trace.ByOtherChain);
        Assert.InRange(other, 1, result.Traces!.Sum(static trace => trace.ByPlaced) - 1);
    }
}

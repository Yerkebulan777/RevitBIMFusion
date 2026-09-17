using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelApplyTests
{
    [Fact]
    public void CandidateKeysAreStableAndNotArrayIndexes()
    {
        var label = new LayoutLabel(7, 3, 1, 10, new LabelPoint(2, 4), new LabelPoint(2, 4), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "wall-a");
        LabelCandidate candidate = LabelCandidates.Default(label);
        Assert.Equal("wall-a:1", candidate.TextKey);
        Assert.NotEqual("7", candidate.TextKey);
        Assert.Contains(':', candidate.CandidateKey);
    }

    [Fact]
    public void IncompleteComponentStaysPartial()
    {
        var result = new LabelApplyComponentResult("g", LabelApplyStatus.NotApplied, false, ["c:0"], SearchStatus: LabelSolveStatus.Unresolved);
        LabelViewApplyResult view = LabelApply.Summarize([result], abortTransaction: false);
        Assert.False(view.Succeeded);
        Assert.True(view.Partial);
        Assert.Equal(1, view.UnresolvedCount);
    }

    [Fact]
    public void TimeLimitDoesNotClaimPlacementIsImpossible()
    {
        var result = new LabelApplyComponentResult("g", LabelApplyStatus.NotApplied, false, ["c:0"], SearchStatus: LabelSolveStatus.TimeLimit, RejectReason: LabelRejectReason.TimeLimit);
        LabelViewApplyResult view = LabelApply.Summarize([result], abortTransaction: false);
        Assert.False(view.Succeeded);
        Assert.DoesNotContain("не найдено допустимое размещение", view.Message);
    }

    [Fact]
    public void SummarizeMessageNamesObstacleWithoutKeys()
    {
        LabelViewApplyResult layout = LabelApply.Summarize(
            [
                new LabelApplyComponentResult("g", LabelApplyStatus.AppliedValidated, false, []),
                new LabelApplyComponentResult("uid:geom", LabelApplyStatus.NotApplied, false, ["b:0", "b:1", "b:2"], LabelSolveStatus.Unresolved, LabelRejectReason.ObstacleBlocked),
            ],
            abortTransaction: false);
        Assert.Contains("препятствие", layout.Message, StringComparison.Ordinal);
        Assert.Contains("3", layout.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("uid", layout.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('|', layout.Message);
        Assert.True(layout.Partial);
    }

    [Fact]
    public void SuccessfulApplyIsValidated()
    {
        var result = new LabelApplyComponentResult("g", LabelApplyStatus.AppliedValidated, false, []);
        Assert.True(LabelApply.Summarize([result], abortTransaction: false).Succeeded);
    }

    [Fact]
    public void MixedApplyFailureIsPartial()
    {
        LabelApplyComponentResult applied = new("a", LabelApplyStatus.AppliedValidated, false, []);
        LabelApplyComponentResult failed = new("b", LabelApplyStatus.ApplyFailure, false, ["c:1"]);
        LabelViewApplyResult view = LabelApply.Summarize([applied, failed], abortTransaction: false);
        Assert.True(view.Partial);
        Assert.False(view.AbortTransaction);
    }

    [Fact]
    public void WriteFailureAborts()
    {
        LabelApplyComponentResult failed = new("a", LabelApplyStatus.ApplyFailure, true, ["c:0"]);
        Assert.True(LabelApply.Summarize([failed], abortTransaction: false).AbortTransaction);
    }

    [Fact]
    public void BatchLayoutExposesComponentsWithStableKeys()
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 10, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "chain");
        LabelComponentPlan component = Assert.Single(LabelBatchLayout.Run([label], [[]], TimeSpan.FromMilliseconds(500)).Plans);
        Assert.Equal("chain:0", Assert.Single(component.TextKeys));
        Assert.NotNull(component.Chosen[0]);
    }
}

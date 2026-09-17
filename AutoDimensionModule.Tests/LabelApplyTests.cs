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
        Assert.True(LabelApply.HasStableKeys(candidate));
        Assert.False(LabelApply.HasStableKeys(candidate with { TextKey = "7" }));
    }

    [Fact]
    public void PreviewRejectsUnstableKeysAndCollidingCandidates()
    {
        LabelCandidate first = Staff("c:0", 0, 0);
        LabelCandidate overlap = Staff("c:1", 0.2, 0);
        LabelCandidate clear = Staff("c:2", 20, 0);
        Assert.False(LabelApply.Preview([first with { TextKey = "0" }], [[]]));
        Assert.False(LabelApply.Preview([first, overlap], [[], []]));
        Assert.True(LabelApply.Preview([first, clear], [[], []]));
        Assert.False(LabelApply.Preview([first], [[new LabelBox(-1, -1, 1, 1)]]));
    }

    [Fact]
    public void IncompleteComponentStaysAtSnapshot()
    {
        LabelCandidate snapshot = Staff("c:0", 0, 0);
        var plan = new LabelComponentPlan("g", ["c:0"], [null], LabelSolveStatus.Unresolved);
        LabelApplyComponentResult result = LabelApply.Decide(plan, [snapshot], [snapshot], [false], [[]], []);
        Assert.Equal(LabelApplyStatus.NotApplied, result.Status);
        LabelViewApplyResult view = LabelApply.Summarize([result], abortTransaction: false);
        Assert.False(view.Succeeded);
        Assert.True(view.Partial);
    }

    [Fact]
    public void TimeLimitDoesNotClaimPlacementIsImpossible()
    {
        LabelCandidate snapshot = Staff("c:0", 0, 0);
        var plan = new LabelComponentPlan("g", ["c:0"], [null], LabelSolveStatus.TimeLimit, LabelRejectReason.TimeLimit);
        LabelApplyComponentResult result = LabelApply.Decide(plan, [snapshot], [snapshot], [false], [[]], []);
        LabelViewApplyResult view = LabelApply.Summarize([result], abortTransaction: false);
        Assert.False(view.Succeeded);
        Assert.DoesNotContain("не найдено допустимое размещение", view.Message);
    }

    [Fact]
    public void ConfirmedStaffResetIsPartial()
    {
        LabelCandidate snapshot = Staff("c:0", 0, 0);
        var plan = new LabelComponentPlan("g", ["c:0"], [null], LabelSolveStatus.Unresolved);
        LabelApplyComponentResult result = LabelApply.ConfirmReset(plan, [snapshot], [snapshot], resetCommitted: true);
        Assert.Equal(LabelApplyStatus.ResetToStaff, result.Status);
        LabelViewApplyResult view = LabelApply.Summarize([result], abortTransaction: false);
        Assert.True(view.Partial);
        Assert.Equal(0, view.UnresolvedCount);
        Assert.Contains("сброс в штатное положение Revit", view.Message);
    }

    [Fact]
    public void FailedStaffResetAborts()
    {
        LabelCandidate snapshot = Staff("c:0", 0, 0);
        var plan = new LabelComponentPlan("g", ["c:0"], [null], LabelSolveStatus.Unresolved);
        LabelApplyComponentResult unread = LabelApply.ConfirmReset(plan, [snapshot], [null], resetCommitted: true);
        Assert.True(unread.RestoreFailed);
        Assert.True(LabelApply.Summarize([unread], abortTransaction: false).AbortTransaction);
    }

    [Fact]
    public void StaffOnlyComponentAppliesWithoutWrites()
    {
        LabelCandidate snapshot = Staff("c:0", 0, 0);
        Assert.Equal(LabelApplyStatus.AppliedValidated, LabelApply.Decide(Plan("g", [snapshot]), [snapshot], [snapshot], [false], [[]], []).Status);
    }

    [Fact]
    public void MidComponentWriteIsApplyFailure()
    {
        LabelCandidate first = Moved("c:0", 0, 0, 4);
        LabelCandidate second = Moved("c:1", 10, 0, 4);
        LabelApplyComponentResult result = LabelApply.Decide(
            Plan("g", [first, second]),
            [Staff("c:0", 0, 0), Staff("c:1", 10, 0)],
            [first, Staff("c:1", 10, 0)],
            [true, false],
            [[], []],
            []);
        Assert.Equal(LabelApplyStatus.ApplyFailure, result.Status);
        Assert.True(result.RestoreFailed);
    }

    [Fact]
    public void SuccessfulApplyIsValidated()
    {
        LabelCandidate chosen = Moved("c:0", 0, 0, 4);
        LabelApplyComponentResult result = LabelApply.Decide(Plan("g", [chosen]), [Staff("c:0", 0, 0)], [chosen], [true], [[]], []);
        Assert.Equal(LabelApplyStatus.AppliedValidated, result.Status);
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
    public void ObserveActualDoesNotInventLeaderPath()
    {
        LabelCandidate intended = Moved("c:0", 0, 0, 4);
        LabelCandidate observed = LabelApply.ObserveActual(intended, new LabelPoint(1, 4));
        Assert.Equal(new LabelPoint(1, 4), observed.Position);
        Assert.False(observed.LeaderPathVerified);
        Assert.True(LabelApply.MatchesForecast(intended, LabelApply.ObserveActual(intended, intended.Position)));
    }

    [Fact]
    public void UnverifiedLeaderPathDoesNotBlockViewSuccess()
    {
        LabelCandidate intended = Moved("c:0", 0, 0, 4);
        LabelCandidate observed = LabelApply.ObserveActual(intended, intended.Position);
        LabelApplyComponentResult result = LabelApply.Decide(Plan("g", [intended]), [Staff("c:0", 0, 0)], [observed], [true], [[]], []);
        Assert.True(result.LeaderPathUnverified);
        Assert.True(LabelApply.Summarize([result], abortTransaction: false).Succeeded);
    }

    [Fact]
    public void RestoreFailureAborts()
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

    private static LabelComponentPlan Plan(string key, IReadOnlyList<LabelCandidate?> chosen)
        => new(key, chosen.Select((candidate, index) => candidate?.TextKey ?? $"{key}:{index}").ToArray(), chosen, LabelSolveStatus.Feasible);

    private static LabelCandidate Staff(string textKey, double x, double y)
    {
        var position = new LabelPoint(x, y);
        return new LabelCandidate(position, new LabelBox(x - 0.5, y - 0.5, x + 0.5, y + 0.5), position, position, position, false, 0, 0, 0, TextKey: textKey, CandidateKey: "1:0:0:0:0");
    }

    private static LabelCandidate Moved(string textKey, double x, double y, double offset)
    {
        var position = new LabelPoint(x, y + offset);
        var origin = new LabelPoint(x, y);
        var elbow = new LabelPoint(x - 0.5, y + offset);
        var end = new LabelPoint(x + 0.5, y + offset);
        return new LabelCandidate(position, new LabelBox(x - 0.5, y + offset - 0.5, x + 0.5, y + offset + 0.5), origin, elbow, end, true, 0, 0, 1, TextKey: textKey, CandidateKey: $"1:1:1:0:{offset}");
    }
}

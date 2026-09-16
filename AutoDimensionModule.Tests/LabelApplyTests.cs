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
        Assert.NotEqual("3", candidate.TextKey);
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
    public void IncompleteComponentStaysAtSnapshotAndIsNotFallbackSuccess()
    {
        LabelCandidate snapshot = Staff("c:0", 0, 0);
        var plan = new LabelComponentPlan("g", ["c:0"], [null], LabelSolveStatus.UnresolvedSearch, false);
        LabelApplyComponentResult result = LabelApply.Decide(plan, [snapshot], [snapshot], [false], [[]], []);
        Assert.Equal(LabelApplyStatus.NotApplied, result.Status);
        Assert.Equal(["c:0"], result.UnresolvedTextKeys);
        LabelViewApplyResult view = LabelApply.Summarize([result], abortTransaction: false);
        Assert.False(view.Succeeded);
        Assert.True(view.Partial);
        Assert.DoesNotContain("доказанно невозможно", view.Message);
        Assert.DoesNotContain("Исходные позиции сохранены", view.Message);
    }

    [Fact]
    public void TimeLimitDoesNotClaimPlacementIsImpossible()
    {
        LabelCandidate snapshot = Staff("c:0", 0, 0);
        var plan = new LabelComponentPlan("g", ["c:0"], [null], LabelSolveStatus.UnresolvedTimeLimit, false);
        LabelApplyComponentResult result = LabelApply.Decide(plan, [snapshot], [snapshot], [false], [[]], []);
        LabelViewApplyResult view = LabelApply.Summarize([result], abortTransaction: false);
        Assert.False(view.Succeeded);
        Assert.DoesNotContain("не найдено допустимое размещение", view.Message);
        Assert.DoesNotContain("доказанно невозможно", view.Message);
        Assert.DoesNotContain("Исходные позиции сохранены", view.Message);
    }

    [Fact]
    public void ResourceLimitDoesNotClaimPlacementIsImpossible()
    {
        LabelCandidate snapshot = Staff("c:0", 0, 0);
        var plan = new LabelComponentPlan("g", ["c:0"], [null], LabelSolveStatus.UnresolvedResourceLimit, false);
        LabelApplyComponentResult result = LabelApply.Decide(plan, [snapshot], [snapshot], [false], [[]], []);
        LabelViewApplyResult view = LabelApply.Summarize([result], abortTransaction: false);
        Assert.False(view.Succeeded);
        Assert.DoesNotContain("не найдено допустимое размещение", view.Message);
        Assert.DoesNotContain("Исходные позиции сохранены", view.Message);
    }

    [Fact]
    public void ConfirmedStaffResetIsSuccessfulFallbackNotUnresolved()
    {
        LabelCandidate snapshot = Staff("c:0", 0, 0);
        var plan = new LabelComponentPlan("g", ["c:0"], [null], LabelSolveStatus.UnresolvedCandidateSet, false);
        LabelApplyComponentResult result = LabelApply.ConfirmReset(plan, [snapshot], [snapshot], resetCommitted: true);
        Assert.Equal(LabelApplyStatus.ResetToStaff, result.Status);
        Assert.False(result.RestoreFailed);
        LabelViewApplyResult view = LabelApply.Summarize([result], abortTransaction: false);
        Assert.False(view.Succeeded);
        Assert.True(view.Partial);
        Assert.Equal(0, view.UnresolvedCount);
        Assert.Contains("сброс в штатное положение Revit", view.Message);
        Assert.DoesNotContain("Исходные позиции сохранены", view.Message);
    }

    [Fact]
    public void FailedStaffResetIsRestoreFailure()
    {
        LabelCandidate snapshot = Staff("c:0", 0, 0);
        var plan = new LabelComponentPlan("g", ["c:0"], [null], LabelSolveStatus.UnresolvedCandidateSet, false);
        LabelApplyComponentResult unread = LabelApply.ConfirmReset(plan, [snapshot], [null], resetCommitted: true);
        LabelApplyComponentResult rejected = LabelApply.ConfirmReset(plan, [snapshot], [snapshot], resetCommitted: false);
        Assert.Equal(LabelApplyStatus.ApplyFailure, unread.Status);
        Assert.True(unread.RestoreFailed);
        Assert.Equal(LabelApplyStatus.ApplyFailure, rejected.Status);
        Assert.True(rejected.RestoreFailed);
        LabelViewApplyResult view = LabelApply.Summarize([unread], abortTransaction: false);
        Assert.True(view.AbortTransaction);
        Assert.DoesNotContain("сброс в штатное положение Revit", view.Message);
    }

    [Fact]
    public void StaffOnlyComponentAppliesWithoutWrites()
    {
        LabelCandidate snapshot = Staff("c:0", 0, 0);
        LabelApplyComponentResult result = LabelApply.Decide(Plan("g", [snapshot]), [snapshot], [snapshot], [false], [[]], []);
        Assert.Equal(LabelApplyStatus.AppliedValidated, result.Status);
    }

    [Fact]
    public void MidComponentWriteKeepsNothingAndMarksApplyFailure()
    {
        LabelCandidate first = Moved("c:0", 0, 0, 4);
        LabelCandidate second = Moved("c:1", 10, 0, 4);
        LabelCandidate snapshotFirst = Staff("c:0", 0, 0);
        LabelCandidate snapshotSecond = Staff("c:1", 10, 0);
        LabelComponentPlan plan = Plan("g", [first, second]);
        LabelApplyComponentResult result = LabelApply.Decide(
            plan,
            [snapshotFirst, snapshotSecond],
            [first, snapshotSecond],
            [true, false],
            [[], []],
            []);
        Assert.Equal(LabelApplyStatus.ApplyFailure, result.Status);
        Assert.True(result.RestoreFailed);
        Assert.False(LabelApply.Restored([snapshotFirst, snapshotSecond], [first, snapshotSecond]));
    }

    [Fact]
    public void LargeDeviationAndChangedLeaderPathAreApplyFailure()
    {
        LabelCandidate intended = Moved("c:0", 0, 0, 4);
        LabelCandidate drifted = LabelApply.Relocate(intended, new LabelPoint(0, 1));
        LabelCandidate bent = intended with { Elbow = new LabelPoint(2, 6) };
        LabelCandidate snapshot = Staff("c:0", 0, 0);
        LabelComponentPlan plan = Plan("g", [intended]);
        Assert.False(LabelApply.MatchesForecast(intended, drifted));
        Assert.False(LabelApply.MatchesForecast(intended, bent));
        LabelApplyComponentResult deviation = LabelApply.Decide(plan, [snapshot], [drifted], [true], [[]], []);
        LabelApplyComponentResult path = LabelApply.Decide(plan, [snapshot], [bent], [true], [[]], []);
        Assert.Equal(LabelApplyStatus.ApplyFailure, deviation.Status);
        Assert.Equal(LabelApplyStatus.ApplyFailure, path.Status);
    }

    [Fact]
    public void SuccessfulApplyIsValidatedAndViewSucceeds()
    {
        LabelCandidate chosen = Moved("c:0", 0, 0, 4);
        LabelCandidate snapshot = Staff("c:0", 0, 0);
        LabelApplyComponentResult result = LabelApply.Decide(Plan("g", [chosen]), [snapshot], [chosen], [true], [[]], []);
        Assert.Equal(LabelApplyStatus.AppliedValidated, result.Status);
        LabelViewApplyResult view = LabelApply.Summarize([result], abortTransaction: false);
        Assert.True(view.Succeeded);
        Assert.False(view.Partial);
        Assert.False(view.AbortTransaction);
    }

    [Fact]
    public void PreferencesUnprovenIsExplicitPartialEvenWhenGeometryApplies()
    {
        LabelCandidate chosen = Moved("c:0", 0, 0, 4);
        LabelCandidate snapshot = Staff("c:0", 0, 0);
        LabelComponentPlan plan = Plan("c:0", [chosen]) with
        {
            PreferencesUnproven = true,
            UnprovenReason = "SearchStatus=FeasibleTimeLimited; size=1; VisitedNodes=0; limited=True; OppositeSide=1; PhaseB=0; ProvenObjectivePrefix=0; OppositeSide выбран, допустимость preferred side не доказана."
        };
        LabelApplyComponentResult result = LabelApply.Decide(plan, [snapshot], [chosen], [true], [[]], []);
        Assert.Equal(LabelApplyStatus.AppliedValidated, result.Status);
        Assert.True(result.PreferencesUnproven);
        LabelViewApplyResult view = LabelApply.Summarize([result], abortTransaction: false);
        Assert.False(view.Succeeded);
        Assert.True(view.Partial);
        Assert.Contains("недоказанными предпочтениями", view.Message);
        Assert.Contains("Элементы:", view.Message);
        Assert.Contains("c:0", view.Message);
        Assert.Contains("SearchStatus=", view.Message);
    }

    [Fact]
    public void MixedApplyFailureKeepsPreviousComponentsAndDoesNotAbort()
    {
        LabelApplyComponentResult applied = new("a", LabelApplyStatus.AppliedValidated, false, false, []);
        LabelApplyComponentResult failed = new("b", LabelApplyStatus.ApplyFailure, false, false, ["c:1"]);
        LabelViewApplyResult view = LabelApply.Summarize([applied, failed], abortTransaction: false);
        Assert.False(view.Succeeded);
        Assert.True(view.Partial);
        Assert.False(view.AbortTransaction);
        Assert.DoesNotContain("Частичный перенос не сохранён", view.Message);
        Assert.Contains("b", view.Components.Select(component => component.ComponentKey));
        Assert.Equal(LabelApplyStatus.AppliedValidated, view.Components[0].Status);
    }

    [Fact]
    public void ApplyFailureWithoutSavedComponentsIsFailureNotPartial()
    {
        LabelApplyComponentResult failed = new("a", LabelApplyStatus.ApplyFailure, false, false, ["c:0"]);
        LabelViewApplyResult view = LabelApply.Summarize([failed], abortTransaction: false);
        Assert.False(view.Succeeded);
        Assert.False(view.Partial);
        Assert.False(view.AbortTransaction);
        Assert.DoesNotContain("Частичный перенос не сохранён", view.Message);
    }

    [Fact]
    public void ObserveActualDoesNotInventLeaderPath()
    {
        LabelCandidate intended = Moved("c:0", 0, 0, 4);
        LabelCandidate observed = LabelApply.ObserveActual(intended, new LabelPoint(1, 4));
        Assert.Equal(new LabelPoint(1, 4), observed.Position);
        Assert.Equal(new LabelPoint(1, 4), observed.Elbow);
        Assert.Equal(new LabelPoint(1, 4), observed.End);
        Assert.False(observed.LeaderPathVerified);
        Assert.NotEqual(intended.Elbow, observed.Elbow);
        Assert.NotEqual(LabelApply.Relocate(intended, new LabelPoint(1, 4)).Elbow, observed.Elbow);
    }

    [Fact]
    public void ObserveActualUsesProvidedLeaderPathWhenVerified()
    {
        LabelCandidate intended = Moved("c:0", 0, 0, 4);
        var elbow = new LabelPoint(0, 5);
        var end = new LabelPoint(3, 5);
        LabelCandidate observed = LabelApply.ObserveActual(intended, new LabelPoint(1, 4), elbow, end);
        Assert.Equal(new LabelPoint(1, 4), observed.Position);
        Assert.Equal(elbow, observed.Elbow);
        Assert.Equal(end, observed.End);
        Assert.True(observed.LeaderPathVerified);
        Assert.True(LabelApply.MatchesForecast(intended with { Elbow = elbow, End = end, Position = new LabelPoint(1, 4) }, observed));
    }

    [Fact]
    public void UnverifiedLeaderPathIsPartialNotFullSuccess()
    {
        LabelCandidate intended = Moved("c:0", 0, 0, 4);
        LabelCandidate observed = LabelApply.ObserveActual(intended, intended.Position);
        Assert.True(LabelApply.MatchesForecast(intended, observed));
        LabelApplyComponentResult result = LabelApply.Decide(Plan("g", [intended]), [Staff("c:0", 0, 0)], [observed], [true], [[]], []);
        Assert.Equal(LabelApplyStatus.AppliedValidated, result.Status);
        Assert.True(result.LeaderPathUnverified);
        LabelViewApplyResult view = LabelApply.Summarize([result], abortTransaction: false);
        Assert.False(view.Succeeded);
        Assert.True(view.Partial);
        Assert.False(view.AbortTransaction);
        Assert.Contains("Путь выноски не проверен", view.Message);
    }

    [Fact]
    public void LockedEnvironmentWithoutLeaderApiKeepsOnlyTextBoxes()
    {
        LabelBox text = new(-1, -1, 1, 1);
        List<LabelBox> boxes = LabelLockedEnvironment.FromKeptTexts([text], leaders: null);
        Assert.Equal(text, Assert.Single(boxes));
        List<LabelBox> withLeader = LabelLockedEnvironment.FromKeptTexts([text], [(new LabelPoint(0, 0), new LabelPoint(0, 4), new LabelPoint(3, 4))]);
        Assert.Equal(2, withLeader.Count);
        Assert.Equal(text, withLeader[0]);
    }

    [Fact]
    public void RestoreFailureAbortsRemainingComponents()
    {
        LabelCandidate chosen = Moved("c:0", 0, 0, 4);
        LabelCandidate snapshot = Staff("c:0", 0, 0);
        LabelApplyComponentResult failed = LabelApply.Decide(Plan("a", [chosen]), [snapshot], [chosen], [true], [[]], []);
        failed = failed with { Status = LabelApplyStatus.ApplyFailure, RestoreFailed = true, UnresolvedTextKeys = ["c:0"] };
        LabelApplyComponentResult skipped = new("b", LabelApplyStatus.NotApplied, false, false, ["c:1"]);
        LabelViewApplyResult view = LabelApply.Summarize([failed, skipped], abortTransaction: false);
        Assert.False(view.Succeeded);
        Assert.False(view.Partial);
        Assert.True(view.AbortTransaction);
    }

    [Fact]
    public void FinalCheckRejectsUnexpectedDependencyBetweenComponents()
    {
        LabelCandidate first = Moved("c:0", 0, 0, 0);
        LabelCandidate second = Moved("c:1", 0.2, 0, 0);
        Assert.False(LabelApply.ValidateTogether([first, second], []));
        Assert.True(LabelApply.ValidateTogether([first, Moved("c:1", 20, 0, 0)], []));
        Assert.False(LabelApply.ValidateTogether([first], [new LabelBox(-1, -1, 1, 1)]));
    }

    [Fact]
    public void BatchLayoutExposesComponentsWithStableKeys()
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 10, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "chain");
        LabelLayoutResult result = LabelBatchLayout.Run([label], [[]], TimeSpan.FromMilliseconds(500));
        LabelComponentPlan component = Assert.Single(result.Plans);
        Assert.Equal("chain:0", Assert.Single(component.TextKeys));
        Assert.Contains(':', component.ComponentKey);
        Assert.NotNull(component.Chosen[0]);
        Assert.Equal("chain:0", component.Chosen[0]!.TextKey);
    }

    private static LabelComponentPlan Plan(string key, IReadOnlyList<LabelCandidate?> chosen)
        => new(key, chosen.Select((candidate, index) => candidate?.TextKey ?? $"{key}:{index}").ToArray(), chosen, LabelSolveStatus.Feasible, false);

    private static LabelCandidate Staff(string textKey, double x, double y)
    {
        var position = new LabelPoint(x, y);
        return new LabelCandidate(position, new LabelBox(x - 0.5, y - 0.5, x + 0.5, y + 0.5), position, position, position, false, 0, 0, 0, 0, TextKey: textKey, CandidateKey: "1:0:0:0:0");
    }

    private static LabelCandidate Moved(string textKey, double x, double y, double offset)
    {
        var position = new LabelPoint(x, y + offset);
        var origin = new LabelPoint(x, y);
        var elbow = new LabelPoint(x - 0.5, y + offset);
        var end = new LabelPoint(x + 0.5, y + offset);
        return new LabelCandidate(position, new LabelBox(x - 0.5, y + offset - 0.5, x + 0.5, y + offset + 0.5), origin, elbow, end, true, offset, 0, 0, 1, TextKey: textKey, CandidateKey: $"1:1:1:0:{offset}");
    }
}

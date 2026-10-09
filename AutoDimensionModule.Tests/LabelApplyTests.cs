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
    public void IncompleteComponentStaysPartialWithoutWritingAnyText()
    {
        LabelCandidate moved = Candidate("c:0", new LabelPoint(1, 0));
        var plan = new LabelComponentPlan(["c:0", "c:1"], [moved, null], LabelSolveStatus.Unresolved, LabelRejectReason.ObstacleBlocked);
        var writes = new List<string>();

        LabelViewApplyResult view = LabelApply.Run([plan], key => Candidate(key, new LabelPoint(0, 0)), (key, _) =>
        {
            writes.Add(key);
            return true;
        });

        Assert.Empty(writes);
        Assert.False(view.Succeeded);
        Assert.True(view.Partial);
        Assert.False(view.AbortTransaction);
        Assert.Equal(1, view.UnresolvedCount);
        LabelApplyComponentResult component = Assert.Single(view.Components);
        Assert.Equal(LabelApplyStatus.NotApplied, component.Status);
        Assert.Equal(["c:1"], component.UnresolvedTextKeys);
        Assert.Equal(LabelRejectReason.ObstacleBlocked, component.RejectReason);
    }

    [Fact]
    public void SummarizeMessageNamesObstacleWithoutKeys()
    {
        LabelViewApplyResult layout = LabelApply.Summarize(
            [
                new LabelApplyComponentResult(LabelApplyStatus.AppliedValidated, false, []),
                new LabelApplyComponentResult(LabelApplyStatus.NotApplied, false, ["b:0", "b:1", "b:2"], LabelRejectReason.ObstacleBlocked),
            ],
            abortTransaction: false);
        Assert.Contains("препятствие", layout.Message, StringComparison.Ordinal);
        Assert.Contains("3", layout.Message, StringComparison.Ordinal);
        Assert.True(layout.Partial);
    }

    [Fact]
    public void SuccessfulApplyWritesCandidatesByStableKeysInPlanOrder()
    {
        var snapshots = new Dictionary<string, LabelCandidate>
        {
            ["c:1"] = Candidate("c:1", new LabelPoint(20, 0)),
            ["c:0"] = Candidate("c:0", new LabelPoint(0, 0)),
        };
        LabelCandidate first = Candidate("c:0", new LabelPoint(0, 2));
        LabelCandidate second = Candidate("c:1", new LabelPoint(20, 3));
        var plan = new LabelComponentPlan(["c:0", "c:1"], [first, second], LabelSolveStatus.Feasible);
        var writes = new List<(string Key, LabelCandidate Candidate)>();

        LabelViewApplyResult view = LabelApply.Run([plan], key => snapshots.GetValueOrDefault(key), (key, candidate) =>
        {
            writes.Add((key, candidate));
            return true;
        });

        Assert.Equal(new[] { ("c:0", first), ("c:1", second) }, writes);
        Assert.True(view.Succeeded);
        Assert.False(view.Partial);
        Assert.False(view.AbortTransaction);
        Assert.Equal(0, view.UnresolvedCount);
        Assert.Equal(LabelApplyStatus.AppliedValidated, Assert.Single(view.Components).Status);
    }

    [Theory]
    [InlineData(true, 0, 0)]
    [InlineData(true, 0.5, 0)]
    [InlineData(true, 1, 0)]
    [InlineData(true, 2, 1)]
    [InlineData(false, 2, 0)]
    public void OnlyDisplacedTextWithLeaderIsWritten(bool hasLeader, double toleranceMultiple, int expectedWrites)
    {
        LabelCandidate candidate = Candidate("c:0", new LabelPoint(0, toleranceMultiple * LabelLayoutConfig.ApplyTolerance), hasLeader);
        var plan = new LabelComponentPlan(["c:0"], [candidate], LabelSolveStatus.Feasible);
        int writes = 0;

        LabelViewApplyResult view = LabelApply.Run([plan], key => Candidate(key, new LabelPoint(0, 0)), (_, _) =>
        {
            writes++;
            return true;
        });

        Assert.Equal(expectedWrites, writes);
        Assert.True(view.Succeeded);
    }

    [Fact]
    public void MissingKeyPreventsComponentWritesAndAllowsNextComponent()
    {
        var failed = new LabelComponentPlan(
            ["c:0", "missing"], [Candidate("c:0", new LabelPoint(1, 0)), Candidate("missing", new LabelPoint(1, 0))], LabelSolveStatus.Feasible);
        var next = new LabelComponentPlan(["next:0"], [Candidate("next:0", new LabelPoint(1, 0))], LabelSolveStatus.Feasible);
        var writes = new List<string>();

        LabelViewApplyResult view = LabelApply.Run([failed, next], key => key == "missing" ? null : Candidate(key, new LabelPoint(0, 0)), (key, _) =>
        {
            writes.Add(key);
            return true;
        });

        Assert.Equal(["next:0"], writes);
        Assert.True(view.Partial);
        Assert.False(view.AbortTransaction);
        Assert.Equal(2, view.UnresolvedCount);
        Assert.Equal(LabelApplyStatus.ApplyFailure, view.Components[0].Status);
        Assert.Equal(LabelRejectReason.ApplyMismatch, view.Components[0].RejectReason);
        Assert.Equal(LabelApplyStatus.AppliedValidated, view.Components[1].Status);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void MismatchedCandidateCountFailsBeforeWriting(int candidateCount)
    {
        LabelCandidate candidate = Candidate("c:0", new LabelPoint(1, 0));
        var plan = new LabelComponentPlan(["c:0"], Enumerable.Repeat<LabelCandidate?>(candidate, candidateCount).ToArray(), LabelSolveStatus.Feasible);
        int writes = 0;

        LabelViewApplyResult view = LabelApply.Run([plan], key => Candidate(key, new LabelPoint(0, 0)), (_, _) =>
        {
            writes++;
            return true;
        });

        Assert.Equal(0, writes);
        Assert.False(view.Succeeded);
        Assert.False(view.AbortTransaction);
        Assert.Equal(LabelRejectReason.ApplyMismatch, Assert.Single(view.Components).RejectReason);
    }

    [Fact]
    public void WriteFailureAbortsRemainingTextAndLaterComponents()
    {
        var first = new LabelComponentPlan(
            ["c:0", "c:1", "c:2"],
            [Candidate("c:0", new LabelPoint(1, 0)), Candidate("c:1", new LabelPoint(1, 0)), Candidate("c:2", new LabelPoint(1, 0))],
            LabelSolveStatus.Feasible);
        var next = new LabelComponentPlan(["next:0"], [Candidate("next:0", new LabelPoint(1, 0))], LabelSolveStatus.Feasible);
        var writes = new List<string>();

        LabelViewApplyResult view = LabelApply.Run([first, next], key => Candidate(key, new LabelPoint(0, 0)), (key, _) =>
        {
            writes.Add(key);
            return key != "c:1";
        });

        Assert.Equal(["c:0", "c:1"], writes);
        Assert.True(view.AbortTransaction);
        Assert.False(view.Succeeded);
        Assert.False(view.Partial);
        Assert.Equal(4, view.UnresolvedCount);
        Assert.Equal(LabelApplyStatus.ApplyFailure, view.Components[0].Status);
        Assert.Equal(LabelRejectReason.RevitWriteFailure, view.Components[0].RejectReason);
        Assert.True(view.Components[0].AbortGroup);
        Assert.Equal(LabelApplyStatus.NotApplied, view.Components[1].Status);
        Assert.Equal(["next:0"], view.Components[1].UnresolvedTextKeys);
    }

    [Fact]
    public void BatchLayoutExposesComponentsWithStableKeys()
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 10, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "chain");
        LabelComponentPlan component = Assert.Single(LabelBatchLayout.Run([label], [[]]).Plans);
        Assert.Equal("chain:0", Assert.Single(component.TextKeys));
        Assert.NotNull(component.Chosen[0]);
    }

    private static LabelCandidate Candidate(string key, LabelPoint position, bool hasLeader = true)
    {
        var frame = new LabelQuad(position, new LabelPoint(1, 0), 1, 0.5);
        return new LabelCandidate(position, frame, position, position, position, hasLeader, 0, 0, TextKey: key);
    }
}

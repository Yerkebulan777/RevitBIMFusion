using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelApplyTests
{
    [Fact]
    public void CandidateKeysAreStableAndNotArrayIndexes()
    {
        var label = new LayoutLabel(7, 3, 1, 10, new LabelPoint(2, 4), new LabelPoint(2, 4), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "wall-a");
        LabelCandidate candidate = LabelCandidates.CreateDefaultCandidate(label);
        Assert.Equal("wall-a:1", candidate.TextKey);
        Assert.NotEqual("7", candidate.TextKey);
        Assert.Contains(':', candidate.CandidateKey);
    }

    [Fact]
    public void IncompleteComponentStaysPartialWithoutWritingAnyText()
    {
        LabelCandidate moved = Candidate("c:0", new LabelPoint(1, 0));
        var plan = new LabelComponentPlan(["c:0", "c:1"], [moved, null], LabelRejectReason.ObstacleBlocked);
        var writes = new List<string>();

        LabelViewApplyResult view = LabelApply.ApplyPlannedPositions([plan], key => Candidate(key, new LabelPoint(0, 0)), (key, _) =>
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
        LabelViewApplyResult layout = LabelApply.SummarizeResults(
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
        var plan = new LabelComponentPlan(["c:0", "c:1"], [first, second]);
        var writes = new List<(string Key, LabelCandidate Candidate)>();

        LabelViewApplyResult view = LabelApply.ApplyPlannedPositions([plan], key => snapshots.GetValueOrDefault(key), (key, candidate) =>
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
        var plan = new LabelComponentPlan(["c:0"], [candidate]);
        int writes = 0;

        LabelViewApplyResult view = LabelApply.ApplyPlannedPositions([plan], key => Candidate(key, new LabelPoint(0, 0)), (_, _) =>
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
            ["c:0", "missing"], [Candidate("c:0", new LabelPoint(1, 0)), Candidate("missing", new LabelPoint(1, 0))]);
        var next = new LabelComponentPlan(["next:0"], [Candidate("next:0", new LabelPoint(1, 0))]);
        var writes = new List<string>();

        LabelViewApplyResult view = LabelApply.ApplyPlannedPositions([failed, next], key => key == "missing" ? null : Candidate(key, new LabelPoint(0, 0)), (key, _) =>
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
        var plan = new LabelComponentPlan(["c:0"], Enumerable.Repeat<LabelCandidate?>(candidate, candidateCount).ToArray());
        int writes = 0;

        LabelViewApplyResult view = LabelApply.ApplyPlannedPositions([plan], key => Candidate(key, new LabelPoint(0, 0)), (_, _) =>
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
            [Candidate("c:0", new LabelPoint(1, 0)), Candidate("c:1", new LabelPoint(1, 0)), Candidate("c:2", new LabelPoint(1, 0))]);
        var next = new LabelComponentPlan(["next:0"], [Candidate("next:0", new LabelPoint(1, 0))]);
        var writes = new List<string>();

        LabelViewApplyResult view = LabelApply.ApplyPlannedPositions([first, next], key => Candidate(key, new LabelPoint(0, 0)), (key, _) =>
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
        LabelComponentPlan component = Assert.Single(LabelBatchLayout.ArrangeLabels([label], [[]]).Plans);
        Assert.Equal("chain:0", Assert.Single(component.TextKeys));
        Assert.NotNull(component.Chosen[0]);
    }

    [Fact]
    public void AppliedPositionsAreConfirmedAfterWritingByKey()
    {
        LabelCandidate[] snapshots = [Candidate("c:0", new LabelPoint(0, 0)), Candidate("c:1", new LabelPoint(20, 0))];
        LabelCandidate[] chosen = [Candidate("c:0", new LabelPoint(0, 2)), Candidate("c:1", new LabelPoint(20, 3))];
        var plan = new LabelComponentPlan(["c:0", "c:1"], chosen);
        var result = new LabelLayoutResult(chosen, 0, [plan]);
        var positions = snapshots.ToDictionary(static candidate => candidate.TextKey, static candidate => candidate.Position);
        var writes = new List<string>();
        var reads = new List<int>();
        LabelViewApplyResult applied = LabelApply.ApplyPlannedPositions([plan], key => snapshots.Single(candidate => candidate.TextKey == key), WritePosition);

        var quality = LabelApply.MeasureAppliedLayout(snapshots, result, applied, ReadPosition, (_, _) => 0);

        Assert.Equal((0, 0, 0), quality);
        Assert.Equal(["c:0", "c:1"], writes);
        Assert.Equal([0, 1], reads);

        bool WritePosition(string key, LabelCandidate candidate)
        {
            writes.Add(key);
            positions[key] = candidate.Position;
            return true;
        }

        LabelPoint? ReadPosition(int i)
        {
            reads.Add(i);
            return positions[snapshots[i].TextKey];
        }
    }

    [Fact]
    public void EmptySnapshotsDoNotReadOrCountObstacles()
    {
        var result = new LabelLayoutResult([], 0);
        LabelViewApplyResult applied = LabelApply.SummarizeResults([], abortTransaction: false);

        var quality = LabelApply.MeasureAppliedLayout([], result, applied,
            _ => throw new InvalidOperationException("Unexpected read"),
            (_, _) => throw new InvalidOperationException("Unexpected obstacle query"));

        Assert.Equal((0, 0, 0), quality);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.5)]
    [InlineData(1)]
    public void AppliedPositionsWithinToleranceKeepChosenGeometry(double toleranceMultiple)
    {
        LabelCandidate snapshot = Candidate("c:0", new LabelPoint(0, -2), hasLeader: false);
        LabelCandidate chosen = Candidate("c:0", new LabelPoint(0, 0), hasLeader: false);
        var result = new LabelLayoutResult([chosen], 0, [new LabelComponentPlan(["c:0"], [chosen])]);
        LabelViewApplyResult applied = LabelApply.SummarizeResults([new LabelApplyComponentResult(LabelApplyStatus.AppliedValidated, false, [])], abortTransaction: false);
        int reads = 0;
        int queries = 0;

        var quality = LabelApply.MeasureAppliedLayout([snapshot], result, applied, ReadPosition, CountObstacleHits);

        Assert.Equal((0, 0, 0), quality);
        Assert.Equal(1, reads);
        Assert.Equal(1, queries);

        LabelPoint? ReadPosition(int _)
        {
            reads++;
            return new LabelPoint(0, toleranceMultiple * LabelLayoutConfig.ApplyTolerance);
        }

        int CountObstacleHits(int i, LabelCandidate candidate)
        {
            queries++;
            Assert.Equal(0, i);
            Assert.Same(chosen, candidate);
            return 0;
        }
    }

    [Fact]
    public void AppliedPositionOutsideToleranceMovesGeometryExceptOrigin()
    {
        LabelCandidate chosen = Candidate("c:0", new LabelPoint(0, 0), hasLeader: false) with
        {
            Origin = new LabelPoint(7, 8),
            Elbow = new LabelPoint(3, 4),
            End = new LabelPoint(5, 6),
        };
        var result = new LabelLayoutResult([chosen], 0, [new LabelComponentPlan(["c:0"], [chosen])]);
        LabelViewApplyResult applied = LabelApply.SummarizeResults([new LabelApplyComponentResult(LabelApplyStatus.AppliedValidated, false, [])], abortTransaction: false);
        var actual = new LabelPoint(0, 2 * LabelLayoutConfig.ApplyTolerance);
        LabelCandidate? confirmed = null;

        var quality = LabelApply.MeasureAppliedLayout([chosen], result, applied, _ => actual, CountObstacleHits);

        Assert.Equal((1, 0, 0), quality);
        Assert.Equal(chosen with
        {
            Position = actual,
            Frame = chosen.Frame with { Center = chosen.Frame.Center + actual },
            Elbow = chosen.Elbow + actual,
            End = chosen.End + actual,
        }, confirmed);

        int CountObstacleHits(int _, LabelCandidate candidate)
        {
            confirmed = candidate;
            return 0;
        }
    }

    [Fact]
    public void UnreadPositionDoesNotPreventLaterReadsBeforeObstacleQueries()
    {
        LabelCandidate[] chosen = [Candidate("c:0", new LabelPoint(10, 0), hasLeader: false), Candidate("c:1", new LabelPoint(0, 0), hasLeader: false)];
        var result = new LabelLayoutResult(chosen, 0, [new LabelComponentPlan(["c:0", "c:1"], chosen)]);
        LabelViewApplyResult applied = LabelApply.SummarizeResults([new LabelApplyComponentResult(LabelApplyStatus.AppliedValidated, false, [])], abortTransaction: false);
        var events = new List<string>();

        var quality = LabelApply.MeasureAppliedLayout(chosen, result, applied, ReadPosition, CountObstacleHits);

        Assert.Equal((1, 0, 1), quality);
        Assert.Equal(["read:0", "read:1", "obstacle:0", "obstacle:1"], events);

        LabelPoint? ReadPosition(int i)
        {
            events.Add("read:" + i);
            return i == 0 ? null : chosen[i].Position;
        }

        int CountObstacleHits(int i, LabelCandidate candidate)
        {
            events.Add("obstacle:" + i);
            Assert.Same(chosen[i], candidate);
            return 0;
        }
    }

    [Fact]
    public void IncompleteComponentConfirmsNeitherTextAndUsesSnapshotForMissingPlacement()
    {
        LabelCandidate[] snapshots = [Candidate("c:0", new LabelPoint(0, 0), hasLeader: false), Candidate("c:1", new LabelPoint(10, 0), hasLeader: false)];
        LabelCandidate chosen = Candidate("c:0", new LabelPoint(0, 2), hasLeader: false);
        var plan = new LabelComponentPlan(["c:0", "c:1"], [chosen, null]);
        var result = new LabelLayoutResult([chosen, null], 1, [plan]);
        LabelViewApplyResult applied = LabelApply.ApplyPlannedPositions([plan], key => snapshots.Single(candidate => candidate.TextKey == key),
            (_, _) => throw new InvalidOperationException("Incomplete component must not write"));
        var reads = new List<int>();
        LabelCandidate[] expected = [chosen, snapshots[1]];

        var quality = LabelApply.MeasureAppliedLayout(snapshots, result, applied, ReadPosition, CountObstacleHits);

        Assert.Equal(LabelApplyStatus.NotApplied, Assert.Single(applied.Components).Status);
        Assert.Equal(1, applied.UnresolvedCount);
        Assert.Equal((2, 0, 0), quality);
        Assert.Equal([0, 1], reads);

        LabelPoint? ReadPosition(int i)
        {
            reads.Add(i);
            return expected[i].Position;
        }

        int CountObstacleHits(int i, LabelCandidate candidate)
        {
            Assert.Same(expected[i], candidate);
            return 0;
        }
    }

    [Theory]
    [InlineData("abort")]
    [InlineData("missing")]
    [InlineData("notApplied")]
    [InlineData("failure")]
    public void UnconfirmedComponentsStillReadEveryPosition(string scenario)
    {
        LabelCandidate chosen = Candidate("c:0", new LabelPoint(0, 0), hasLeader: false);
        var result = new LabelLayoutResult([chosen], 0, [new LabelComponentPlan(["c:0"], [chosen])]);
        LabelApplyStatus status = scenario switch
        {
            "notApplied" => LabelApplyStatus.NotApplied,
            "failure" => LabelApplyStatus.ApplyFailure,
            _ => LabelApplyStatus.AppliedValidated,
        };
        LabelApplyComponentResult[] components = scenario == "missing" ? [] : [new LabelApplyComponentResult(status, false, [])];
        LabelViewApplyResult applied = LabelApply.SummarizeResults(components, abortTransaction: scenario == "abort");
        int reads = 0;

        var quality = LabelApply.MeasureAppliedLayout([chosen], result, applied, ReadPosition, CountObstacleHits);

        Assert.Equal((1, 0, 0), quality);
        Assert.Equal(1, reads);

        LabelPoint? ReadPosition(int _)
        {
            reads++;
            return chosen.Position;
        }

        int CountObstacleHits(int _, LabelCandidate candidate)
        {
            Assert.Same(chosen, candidate);
            return 0;
        }
    }

    [Fact]
    public void AppliedKeysFollowSnapshotsRatherThanPlanOrderOrChosenKeys()
    {
        LabelCandidate[] snapshots = [Candidate("b", new LabelPoint(10, 0), hasLeader: false), Candidate("a", new LabelPoint(0, 0), hasLeader: false)];
        LabelCandidate[] chosen = [snapshots[0] with { TextKey = "chosen:b" }, snapshots[1] with { TextKey = "chosen:a" }];
        var result = new LabelLayoutResult(chosen, 0, [new LabelComponentPlan(["a", "b"], [chosen[1], chosen[0]])]);
        LabelViewApplyResult applied = LabelApply.SummarizeResults([new LabelApplyComponentResult(LabelApplyStatus.AppliedValidated, false, [])], abortTransaction: false);
        var reads = new List<int>();

        var quality = LabelApply.MeasureAppliedLayout(snapshots, result, applied, ReadPosition, (_, _) => 0);

        Assert.Equal((0, 0, 0), quality);
        Assert.Equal([0, 1], reads);

        LabelPoint? ReadPosition(int i)
        {
            reads.Add(i);
            return chosen[i].Position;
        }
    }

    [Fact]
    public void AppliedKeysAreCaseSensitive()
    {
        LabelCandidate snapshot = Candidate("A", new LabelPoint(0, 0), hasLeader: false);
        LabelCandidate chosen = snapshot with { TextKey = "a" };
        var result = new LabelLayoutResult([chosen], 0, [new LabelComponentPlan(["a"], [chosen])]);
        LabelViewApplyResult applied = LabelApply.SummarizeResults([new LabelApplyComponentResult(LabelApplyStatus.AppliedValidated, false, [])], abortTransaction: false);

        var quality = LabelApply.MeasureAppliedLayout([snapshot], result, applied, _ => chosen.Position, (_, _) => 0);

        Assert.Equal((1, 0, 0), quality);
    }

    [Fact]
    public void ActualPositionCreatesTextConflict()
    {
        LabelCandidate[] chosen = [Candidate("c:0", new LabelPoint(0, 0), hasLeader: false), Candidate("c:1", new LabelPoint(10, 0), hasLeader: false)];
        var result = new LabelLayoutResult(chosen, 0, [new LabelComponentPlan(["c:0", "c:1"], chosen)]);
        LabelViewApplyResult applied = LabelApply.SummarizeResults([new LabelApplyComponentResult(LabelApplyStatus.AppliedValidated, false, [])], abortTransaction: false);

        var quality = LabelApply.MeasureAppliedLayout(chosen, result, applied, _ => chosen[0].Position, (_, _) => 0);

        Assert.Equal((1, 1, 0), quality);
    }

    [Fact]
    public void UnreadChosenGeometryStillCountsObstacleHits()
    {
        LabelCandidate snapshot = Candidate("c:0", new LabelPoint(0, 0), hasLeader: false);
        LabelCandidate chosen = Candidate("c:0", new LabelPoint(0, 2), hasLeader: false);
        var result = new LabelLayoutResult([chosen], 0, [new LabelComponentPlan(["c:0"], [chosen])]);
        LabelViewApplyResult applied = LabelApply.SummarizeResults([new LabelApplyComponentResult(LabelApplyStatus.AppliedValidated, false, [])], abortTransaction: false);

        var quality = LabelApply.MeasureAppliedLayout([snapshot], result, applied, _ => null, CountObstacleHits);

        Assert.Equal((1, 2, 1), quality);

        int CountObstacleHits(int i, LabelCandidate candidate)
        {
            Assert.Equal(0, i);
            Assert.Same(chosen, candidate);
            return 2;
        }
    }

    [Fact]
    public void ShortPlacementsAndExtraComponentsKeepSnapshotIndexing()
    {
        LabelCandidate[] snapshots = [Candidate("c:0", new LabelPoint(0, 0), hasLeader: false), Candidate("c:1", new LabelPoint(10, 0), hasLeader: false)];
        var result = new LabelLayoutResult([snapshots[0]], 1, [new LabelComponentPlan(["c:0"], [snapshots[0]])]);
        LabelViewApplyResult applied = LabelApply.SummarizeResults(
            [new LabelApplyComponentResult(LabelApplyStatus.AppliedValidated, false, []), new LabelApplyComponentResult(LabelApplyStatus.AppliedValidated, false, [])], abortTransaction: false);
        var reads = new List<int>();
        var queries = new List<int>();

        var quality = LabelApply.MeasureAppliedLayout(snapshots, result, applied, ReadPosition, CountObstacleHits);

        Assert.Equal((1, 0, 0), quality);
        Assert.Equal([0, 1], reads);
        Assert.Equal([0, 1], queries);

        LabelPoint? ReadPosition(int i)
        {
            reads.Add(i);
            return snapshots[i].Position;
        }

        int CountObstacleHits(int i, LabelCandidate candidate)
        {
            queries.Add(i);
            Assert.Same(snapshots[i], candidate);
            return 0;
        }
    }

    private static LabelCandidate Candidate(string key, LabelPoint position, bool hasLeader = true)
    {
        var frame = new LabelQuad(position, new LabelPoint(1, 0), 1, 0.5);
        return new LabelCandidate(position, frame, position, position, position, hasLeader, 0, 0, TextKey: key);
    }
}

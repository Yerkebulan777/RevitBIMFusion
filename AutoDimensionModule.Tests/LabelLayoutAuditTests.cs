using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelLayoutAuditTests
{
    [Fact]
    public void FreeTextStaysAtDefault()
    {
        LayoutLabel label = Fit(0, 0);
        LabelLayoutResult result = Run([label]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(LabelCandidates.Default(label).Position, result.Placements[0]!.Position);
        Assert.False(result.Placements[0]!.HasLeader);
        Assert.Equal(LabelRejectReason.None, Assert.Single(result.Plans).RejectReason);
    }

    [Fact]
    public void TwoOverlappingFitsStayAtStaff()
    {
        LabelLayoutResult result = Run([Fit(0, 0), Fit(1, 0) with { ChainId = 1 }]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.All(result.Placements, candidate => Assert.False(candidate!.HasLeader));
    }

    [Fact]
    public void FitStaysAtStaffWhenObstacleCoversDefault()
    {
        LayoutLabel label = Fit(0, 0);
        LabelCandidate staff = LabelCandidates.Default(label);
        LabelBox staffInterior = new(staff.Box.MinX + 0.2, staff.Box.MinY + 0.2, staff.Box.MaxX - 0.2, staff.Box.MaxY - 0.2);
        LabelLayoutResult result = LabelBatchLayout.Run([label], [[staffInterior]], TimeSpan.FromMilliseconds(500));
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(staff.CandidateKey, result.Placements[0]!.CandidateKey);
        Assert.False(result.Placements[0]!.HasLeader);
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
    public void TerminalShortHasBothAlongDirections()
    {
        LayoutLabel label = Short(0, 0, 0);
        IReadOnlyList<LabelCandidate> pool = LabelCandidates.Build(label, new LabelRole(LabelKind.TerminalShort, AlongEscape.Both));
        Assert.True(pool.Count <= LabelLayoutConfig.MaxCandidatesPerLabel);
        Assert.Contains(pool, candidate => candidate.AlongShift < 0 && candidate.Phase == 0);
        Assert.Contains(pool, candidate => candidate.AlongShift > 0 && candidate.Phase == 0);
        Assert.Contains(pool, candidate => candidate.Row >= 1 && candidate.Side > 0);
        Assert.Contains(pool, candidate => candidate.Row >= 1 && candidate.Side < 0);
        Assert.Contains(LabelCandidates.Build(label, new LabelRole(LabelKind.InnerShort, AlongEscape.None)), candidate => candidate.Side < 0);
    }

    [Fact]
    public void ChainEndTerminalAddsOppositeRaisedLikeInner()
    {
        LayoutLabel label = Short(0, 0, 0);
        IReadOnlyList<LabelCandidate> pool = LabelCandidates.Build(label, new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive));
        Assert.Contains(pool, candidate => candidate.Phase == 0 && candidate.Side > 0 && candidate.AlongShift > 0);
        Assert.Contains(pool, candidate => candidate.Row >= 1 && candidate.Side > 0);
        Assert.Contains(pool, candidate => candidate.Row >= 1 && candidate.Side < 0 && candidate.AlongShift < 0);
        Assert.Contains(pool, candidate => candidate.Row >= 1 && candidate.Side < 0 && candidate.AlongShift > 0);
        Assert.DoesNotContain(pool, candidate => candidate.Side < 0 && candidate.Row == 0);
        Assert.All(pool.Where(candidate => candidate.Side < 0), candidate => Assert.Equal(LabelKind.InnerShort, candidate.Kind));
    }

    [Fact]
    public void ObstacleBlockedHasExplicitReason()
    {
        LabelLayoutResult result = LabelBatchLayout.Run([Short(0, 0, 0)], [[new LabelBox(-1000, -1000, 1000, 1000)]], TimeSpan.FromMilliseconds(500));
        Assert.Equal(1, result.UnresolvedCount);
        Assert.Equal(LabelRejectReason.ObstacleBlocked, Assert.Single(result.Plans).RejectReason);
        Assert.NotEmpty(Assert.Single(result.Plans).RejectedBoxes ?? []);
    }

    [Fact]
    public void RepeatRunKeepsIdenticalKeysAndPositions()
    {
        LayoutLabel[] labels = [Fit(0, 0), Short(1, 0.7, 1), Short(2, 1.4, 2)];
        LabelLayoutResult first = Run(labels);
        LabelLayoutResult second = Run(labels);
        Assert.Equal(Keys(first), Keys(second));
    }

    private static LayoutLabel Fit(int id, double x) =>
        new(id, id, 0, 10, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: $"f{id}");

    private static LayoutLabel Short(int id, double x, int sequence) =>
        new(id, 0, sequence, 0.7, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "s");

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels)
    {
        IReadOnlyList<LabelBox> empty = [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(empty, labels.Count).ToArray(), TimeSpan.FromMilliseconds(500));
    }

    private static Dictionary<string, string> Keys(LabelLayoutResult result) =>
        result.Placements.Where(candidate => candidate is not null).ToDictionary(candidate => candidate!.TextKey, candidate => candidate!.CandidateKey, StringComparer.Ordinal);

    private static void AssertClear(LabelLayoutResult result)
    {
        for (int i = 0; i < result.Placements.Length; i++)
        {
            for (int j = 0; j < i; j++)
            {
                Assert.False(LabelGeometry.Conflicts(result.Placements[i]!, result.Placements[j]!));
            }
        }
    }
}

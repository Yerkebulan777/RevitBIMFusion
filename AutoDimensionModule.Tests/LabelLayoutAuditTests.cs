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
        Assert.Equal(0, result.Placements[0]!.DistanceFromDefault, 9);
        Assert.Equal(LabelRejectReason.None, Assert.Single(result.Records).RejectReason);
    }

    [Fact]
    public void TwoOverlappingTextsMoveTheMinimumSet()
    {
        LayoutLabel[] labels = [Fit(0, 0), Fit(1, 0) with { ChainId = 1 }];
        LabelLayoutResult result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        int moved = result.Placements.Count(candidate => candidate!.HasLeader);
        Assert.InRange(moved, 1, 2);
        Assert.Contains(result.Placements, candidate => candidate!.HasLeader);
    }

    [Fact]
    public void NextNearestIsChosenWhenClosestIsBlocked()
    {
        LayoutLabel label = Fit(0, 0);
        IReadOnlyList<LabelCandidate> pool = LabelCandidates.Build(label, new LabelRole(LabelKind.Fit, AlongEscape.None));
        LabelCandidate staff = pool[0];
        LabelBox staffInterior = new(staff.Box.MinX + 0.2, staff.Box.MinY + 0.2, staff.Box.MaxX - 0.2, staff.Box.MaxY - 0.2);
        LabelCandidate next = pool.First(candidate => candidate.CandidateKey != staff.CandidateKey && !LabelGeometry.IntersectsObstacle(candidate, staffInterior));
        LabelLayoutResult result = LabelBatchLayout.Run([label], [[staffInterior]], TimeSpan.FromMilliseconds(500));
        Assert.Equal(0, result.UnresolvedCount);
        Assert.NotEqual(staff.CandidateKey, result.Placements[0]!.CandidateKey);
        Assert.Equal(next.CandidateKey, result.Placements[0]!.CandidateKey);
    }

    [Fact]
    public void InputPermutationKeepsCandidateKeys()
    {
        LayoutLabel[] forward = [Fit(0, 0), Short(1, 0.7, 1), Short(2, 1.4, 2)];
        LayoutLabel[] reverse = [forward[2], forward[1], forward[0]];
        Dictionary<string, string> first = Keys(Run(forward));
        Dictionary<string, string> second = Keys(Run(reverse));
        Assert.Equal(first, second);
        Assert.Equal(first, Keys(Run(forward)));
    }

    [Fact]
    public void HorizontalAndVerticalChainsStayFeasible()
    {
        LayoutLabel horizontal = Short(0, 0, 0);
        LayoutLabel vertical = Short(1, 0, 0) with
        {
            Along = new LabelPoint(0, 1),
            Normal = new LabelPoint(-1, 0),
            ChainId = 1,
            ChainKey = "v"
        };
        LabelLayoutResult result = Run([horizontal, vertical]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(new LabelPoint(1, 0), horizontal.Along);
        Assert.Equal(new LabelPoint(0, 1), vertical.Along);
        AssertClear(result);
    }

    [Fact]
    public void TerminalShortHasBothAlongAndBothNormalSides()
    {
        LayoutLabel label = Short(0, 0, 0);
        IReadOnlyList<LabelCandidate> pool = LabelCandidates.Build(label, new LabelRole(LabelKind.TerminalShort, AlongEscape.Both), range: LabelSearchRange.Wide);
        Assert.True(pool.Count <= LabelLayoutConfig.MaxCandidatesPerLabel);
        Assert.Contains(pool, candidate => candidate.AlongShift < 0 && candidate.Phase == 0);
        Assert.Contains(pool, candidate => candidate.AlongShift > 0 && candidate.Phase == 0);
        Assert.Contains(pool, candidate => candidate.Side > 0 && candidate.Row >= 1);
        Assert.Contains(LabelCandidates.Build(label, new LabelRole(LabelKind.InnerShort, AlongEscape.None)), candidate => candidate.Side < 0);
    }

    [Fact]
    public void WideTerminalPoolNeverExceedsMaxCandidatesPerLabel()
    {
        LayoutLabel label = Short(0, 0, 0) with { InnerAlongStep = 20 };
        foreach (LabelSearchRange range in LabelSearchRange.Stages)
        {
            IReadOnlyList<LabelCandidate> pool = LabelCandidates.Build(label, new LabelRole(LabelKind.TerminalShort, AlongEscape.Both), range: range);
            Assert.True(pool.Count <= range.CandidateCap, range.ToString());
            Assert.True(pool.Count <= LabelLayoutConfig.MaxCandidatesPerLabel);
        }
    }

    [Fact]
    public void ObstacleBlockedHasExplicitReason()
    {
        LayoutLabel label = Short(0, 0, 0);
        IReadOnlyList<LabelBox> blocked = [new LabelBox(-1000, -1000, 1000, 1000)];
        LabelLayoutResult result = LabelBatchLayout.Run([label], [blocked], TimeSpan.FromMilliseconds(500));
        Assert.Equal(1, result.UnresolvedCount);
        LabelTextDiagnostic diagnostic = Assert.Single(result.Records);
        Assert.Equal(LabelRejectReason.ObstacleBlocked, diagnostic.RejectReason);
        Assert.True(diagnostic.CandidatesRejectedByObstacle > 0);
        Assert.NotEmpty(diagnostic.RejectedBoxes);
        Assert.Equal(string.Empty, diagnostic.SelectedCandidate);
    }

    [Fact]
    public void WideTerminalCapKeepsNearerPhaseBBeforeFartherRows()
    {
        LayoutLabel label = Short(0, 0, 0);
        IReadOnlyList<LabelCandidate> pool = LabelCandidates.Build(label, new LabelRole(LabelKind.TerminalShort, AlongEscape.Both), range: LabelSearchRange.Wide);
        Assert.True(pool.Count <= LabelLayoutConfig.MaxCandidatesPerLabel);
        Assert.Contains(pool, candidate => candidate.Phase == 1 && candidate.Step == 5 && candidate.Row == 1);
        for (int i = 1; i < pool.Count; i++)
        {
            Assert.True(LabelGroupSolver.ComparePreference(pool[i - 1], pool[i]) <= 0, $"{pool[i - 1].CandidateKey} then {pool[i].CandidateKey}");
        }
    }

    [Fact]
    public void RepeatRunKeepsIdenticalKeysAndPositions()
    {
        LayoutLabel[] labels = [Fit(0, 0), Short(1, 0.7, 1), Short(2, 1.4, 2)];
        LabelLayoutResult first = Run(labels);
        LabelLayoutResult second = Run(labels);
        Assert.Equal(Keys(first), Keys(second));
        for (int i = 0; i < labels.Length; i++)
        {
            Assert.Equal(first.Placements[i]!.Position, second.Placements[i]!.Position);
            Assert.Equal(first.Placements[i]!.CandidateKey, second.Placements[i]!.CandidateKey);
        }
    }

    [Fact]
    public void ApplyForecastMatchesObservedStaffGeometry()
    {
        LayoutLabel label = Fit(0, 0);
        LabelCandidate intended = LabelCandidates.Default(label);
        LabelCandidate observed = LabelApply.ObserveActual(intended, intended.Position);
        Assert.True(LabelApply.MatchesForecast(intended, observed));
        Assert.True(LabelApply.HasStableKeys(intended));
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
                Assert.False(LabelGeometry.Blocks(result.Placements[i]!, result.Placements[j]!));
            }
        }
    }
}

using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelCandidatesPoolTests
{
    [Fact]
    public void FreeFittingTextDoesNotProbeAlternativePositions()
    {
        LayoutLabel label = Label(LabelKind.FitLong);

        LabelCandidate candidate = LabelCandidates.EnumerateCandidates(label, new LabelRole(LabelKind.FitLong, AlongDirection.None), null).First();

        Assert.Equal(label.DefaultPosition, candidate.Position);
        Assert.False(candidate.HasLeader);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(-2)]
    public void FittingPoolPreservesPriorityWhenDefaultIsShifted(double shift)
    {
        LayoutLabel label = Label(LabelKind.FitLong) with
        {
            DefaultPosition = new LabelPoint(shift, 0),
        };
        IReadOnlyList<LabelCandidate> pool = LabelCandidates.BuildCandidates(label, new LabelRole(LabelKind.FitLong, AlongDirection.None));

        Assert.Single(pool, candidate => candidate.Row == 0 && candidate.Step == 0);
        for (int i = 1; i < pool.Count; i++)
        {
            Assert.True(LabelCandidates.ComparePreference(pool[i - 1], pool[i]) <= 0);
        }
    }

    [Theory]
    [InlineData("FitLong", 0)]
    [InlineData("FitMedium", 0)]
    [InlineData("ChainEndShort", 1)]
    [InlineData("ChainEndShort", 2)]
    [InlineData("ChainEndShort", 3)]
    [InlineData("IsolatedShort", 0)]
    [InlineData("RowShort", 0)]
    public void BuildIsSortedByPreference(string kindName, int escapeValue)
    {
        LabelKind kind = Enum.Parse<LabelKind>(kindName);
        var escape = (AlongDirection)escapeValue;
        LayoutLabel label = Label(kind);
        IReadOnlyList<LabelCandidate> pool = LabelCandidates.BuildCandidates(label, new LabelRole(kind, escape));
        for (int i = 1; i < pool.Count; i++)
        {
            Assert.True(LabelCandidates.ComparePreference(pool[i - 1], pool[i]) <= 0);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreferredAlongDirectionIsTriedBeforeOpposite(bool towardPositive)
    {
        AlongDirection preferred = towardPositive ? AlongDirection.Positive : AlongDirection.Negative;
        LayoutLabel label = Label(LabelKind.RowShort);
        IReadOnlyList<LabelCandidate> pool = LabelCandidates.BuildCandidates(label, new LabelRole(LabelKind.RowShort, AlongDirection.None, preferred));
        LabelCandidate toward = Assert.Single(pool, candidate => candidate.Side == 1 && candidate.Row == 1 && candidate.Step == 1 && candidate.AgainstPreferred == 0);
        LabelCandidate away = Assert.Single(pool, candidate => candidate.Side == 1 && candidate.Row == 1 && candidate.Step == 1 && candidate.AgainstPreferred == 1);
        Assert.Equal(towardPositive, toward.AlongShift > 0);
        Assert.True(LabelCandidates.ComparePreference(toward, away) < 0);
    }

    [Fact]
    public void OppositeSideHasConfiguredRows()
    {
        var role = new LabelRole(LabelKind.ChainEndShort, AlongDirection.Both);
        IReadOnlyList<LabelCandidate> pool = LabelCandidates.BuildCandidates(Label(LabelKind.ChainEndShort), role);
        Assert.Equal(3 * LabelLayoutConfig.MaxAlongSteps * 2, pool.Count(candidate => candidate.Side == -1));
        Assert.Equal(3, pool.Max(candidate => candidate.Row));
        Assert.True(LabelLayoutConfig.MaxStandaloneRows < LabelLayoutConfig.MaxRows);
    }

    [Fact]
    public void EnumerateReusesCreatedCache()
    {
        LayoutLabel label = Label(LabelKind.ChainEndShort);
        var role = new LabelRole(LabelKind.ChainEndShort, AlongDirection.Both);
        var cache = new Dictionary<LabelSlotKey, LabelCandidate>();
        LabelCandidate[] first = [.. LabelCandidates.EnumerateCandidates(label, role, cache).Take(7)];
        Assert.Equal(7, cache.Count);
        LabelCandidate[] second = [.. LabelCandidates.EnumerateCandidates(label, role, cache).Take(7)];
        Assert.Equal(7, cache.Count);
        for (int i = 0; i < first.Length; i++)
        {
            Assert.Same(first[i], second[i]);
        }
    }

    private static LayoutLabel Label(LabelKind kind)
    {
        var origin = new LabelPoint(0, 0);
        double length = kind == LabelKind.FitLong ? 12 : kind == LabelKind.FitMedium ? 6 : 0.7;
        return new LayoutLabel(0, 0, 0, length, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
    }
}

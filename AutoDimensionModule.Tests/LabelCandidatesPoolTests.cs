using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelCandidatesPoolTests
{
    [Fact]
    public void FreeFittingTextDoesNotProbeAlternativePositions()
    {
        int roomChecks = 0;
        LayoutLabel label = Label(LabelKind.Fit) with
        {
            StaysInRoom = _ => { roomChecks++; return true; },
        };

        LabelCandidate candidate = LabelCandidates.EnumerateCandidates(label, new LabelRole(LabelKind.Fit, AlongDirection.None), null).First();

        Assert.Equal(label.DefaultPosition, candidate.Position);
        Assert.False(candidate.HasLeader);
        Assert.True(roomChecks <= 2, $"Probed {roomChecks} rooms before returning the free default position");
    }

    [Theory]
    [InlineData(0, -100)]
    [InlineData(0, 1)]
    [InlineData(2, -100)]
    [InlineData(-2, -100)]
    public void FittingPoolPreservesPriorityWhenDefaultIsShiftedOrOutsideRoom(double shift, double roomStart)
    {
        LayoutLabel label = Label(LabelKind.Fit) with
        {
            DefaultPosition = new LabelPoint(shift, 0),
            StaysInRoom = point => point.X >= roomStart,
        };
        IReadOnlyList<LabelCandidate> pool = LabelCandidates.BuildCandidates(label, new LabelRole(LabelKind.Fit, AlongDirection.None));

        Assert.Single(pool, candidate => candidate.Row == 0 && candidate.Step == 0);
        for (int i = 1; i < pool.Count; i++)
        {
            Assert.True(LabelCandidates.ComparePreference(pool[i - 1], pool[i]) <= 0);
        }
    }

    [Theory]
    [InlineData("Fit", 0)]
    [InlineData("RowShort", 0)]
    [InlineData("LineShort", 1)]
    [InlineData("LineShort", 2)]
    [InlineData("LineShort", 3)]
    public void BuildIsSortedByPreference(string kindName, int escapeValue)
    {
        LabelKind kind = kindName == "Fit" ? LabelKind.Fit : kindName == "RowShort" ? LabelKind.RowShort : LabelKind.LineShort;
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
    public void OppositeSideHasAllRows()
    {
        var role = new LabelRole(LabelKind.LineShort, AlongDirection.Both);
        IReadOnlyList<LabelCandidate> pool = LabelCandidates.BuildCandidates(Label(LabelKind.LineShort), role);
        Assert.Equal(3 * LabelLayoutConfig.MaxAlongSteps * 2, pool.Count(candidate => candidate.Side == -1));
        Assert.Equal(3, pool.Max(candidate => candidate.Row));
        Assert.True(LabelLayoutConfig.MaxStandaloneRows < LabelLayoutConfig.MaxRows);
    }

    [Fact]
    public void EnumerateReusesCreatedCache()
    {
        LayoutLabel label = Label(LabelKind.LineShort);
        var role = new LabelRole(LabelKind.LineShort, AlongDirection.Both);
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
        double length = kind == LabelKind.Fit ? 10 : 0.7;
        return new LayoutLabel(0, 0, 0, length, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
    }
}

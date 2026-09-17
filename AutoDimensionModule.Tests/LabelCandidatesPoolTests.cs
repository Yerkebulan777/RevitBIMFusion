using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelCandidatesPoolTests
{
    [Theory]
    [InlineData("Fit", 0)]
    [InlineData("InnerShort", 0)]
    [InlineData("TerminalShort", 1)]
    [InlineData("TerminalShort", 2)]
    [InlineData("TerminalShort", 3)]
    public void BuildDoesNotExceedCap(string kindName, int escapeValue)
    {
        LabelKind kind = kindName == "Fit" ? LabelKind.Fit : kindName == "InnerShort" ? LabelKind.InnerShort : LabelKind.TerminalShort;
        var escape = (AlongEscape)escapeValue;
        LayoutLabel label = Label(kind);
        IReadOnlyList<LabelCandidate> pool = LabelCandidates.Build(label, new LabelRole(kind, escape));
        Assert.True(pool.Count <= LabelLayoutConfig.MaxCandidatesPerLabel);
        Assert.True(pool.Count <= LabelSearchRange.All.CandidateCap);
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
        AlongEscape preferred = towardPositive ? AlongEscape.Positive : AlongEscape.Negative;
        LayoutLabel label = Label(LabelKind.InnerShort);
        IReadOnlyList<LabelCandidate> pool = LabelCandidates.Build(label, new LabelRole(LabelKind.InnerShort, AlongEscape.None, preferred));
        LabelCandidate toward = Assert.Single(pool, candidate => candidate.Side == 1 && candidate.Row == 1 && candidate.Step == 1 && candidate.AgainstPreferred == 0);
        LabelCandidate away = Assert.Single(pool, candidate => candidate.Side == 1 && candidate.Row == 1 && candidate.Step == 1 && candidate.AgainstPreferred == 1);
        Assert.Equal(towardPositive, toward.AlongShift > 0);
        Assert.True(LabelCandidates.ComparePreference(toward, away) < 0);
    }

    [Fact]
    public void EnumerateReusesCreatedCache()
    {
        LayoutLabel label = Label(LabelKind.TerminalShort);
        var role = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
        var cache = new Dictionary<string, LabelCandidate>();
        LabelCandidate[] first = [.. LabelCandidates.Enumerate(label, role, LabelSearchRange.All, cache).Take(7)];
        Assert.Equal(7, cache.Count);
        LabelCandidate[] second = [.. LabelCandidates.Enumerate(label, role, LabelSearchRange.All, cache).Take(7)];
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
        return new LayoutLabel(0, 0, 0, length, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, InnerAlongStep: 20);
    }
}

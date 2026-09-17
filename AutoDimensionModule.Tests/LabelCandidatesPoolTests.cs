using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelCandidatesPoolTests
{
    public static TheoryData<string, int, string> PoolCases()
    {
        var data = new TheoryData<string, int, string>();
        (string Kind, int Escape)[] roles =
        [
            ("Fit", 0),
            ("InnerShort", 0),
            ("TerminalShort", 1),
            ("TerminalShort", 2),
            ("TerminalShort", 3),
        ];
        foreach ((string kind, int escape) in roles)
        {
            foreach (LabelSearchRange range in LabelSearchRange.Stages)
            {
                data.Add(kind, escape, range.Name);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(PoolCases))]
    public void RankedPoolMatchesFullGenerateThenCap(string kindName, int escapeValue, string stage)
    {
        LabelKind kind = Kind(kindName);
        var escape = (AlongEscape)escapeValue;
        LabelSearchRange range = Range(stage);
        LayoutLabel label = Label(kind);
        var role = new LabelRole(kind, escape);
        IReadOnlyList<LabelCandidate> expected = LabelCandidates.Ranked(LabelCandidates.Unranked(label, role, range), range.CandidateCap);
        IReadOnlyList<LabelCandidate> actual = LabelCandidates.Build(label, role, range: range);
        Assert.Equal(expected, actual);
        Assert.True(actual.Count <= range.CandidateCap);
        if (kind == LabelKind.TerminalShort && escape == AlongEscape.Both && range.Name == LabelSearchRange.Wide.Name)
        {
            Assert.True(LabelCandidates.Unranked(label, role, range).Count > range.CandidateCap);
        }
    }

    [Theory]
    [MemberData(nameof(PoolCases))]
    public void StageCacheKeepsRankedPool(string kindName, int escapeValue, string stage)
    {
        LabelKind kind = Kind(kindName);
        var escape = (AlongEscape)escapeValue;
        LabelSearchRange range = Range(stage);
        LayoutLabel label = Label(kind);
        var role = new LabelRole(kind, escape);
        var created = new Dictionary<string, LabelCandidate>();
        foreach (LabelSearchRange previous in LabelSearchRange.Stages)
        {
            LabelCandidates.Build(label, role, range: previous, created: created);
            if (previous.Name == range.Name)
            {
                break;
            }
        }

        IReadOnlyList<LabelCandidate> cached = LabelCandidates.Build(label, role, range: range, created: created);
        IReadOnlyList<LabelCandidate> fresh = LabelCandidates.Build(label, role, range: range);
        Assert.Equal(fresh, cached);
    }

    private static LabelKind Kind(string name) => name switch
    {
        "Fit" => LabelKind.Fit,
        "InnerShort" => LabelKind.InnerShort,
        _ => LabelKind.TerminalShort,
    };

    private static LabelSearchRange Range(string name)
    {
        foreach (LabelSearchRange range in LabelSearchRange.Stages)
        {
            if (range.Name == name)
            {
                return range;
            }
        }

        throw new InvalidOperationException(name);
    }

    private static LayoutLabel Label(LabelKind kind)
    {
        var origin = new LabelPoint(0, 0);
        double length = kind == LabelKind.Fit ? 10 : 0.7;
        return new LayoutLabel(0, 0, 0, length, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, TerminalGap: 0.5, InnerAlongStep: 20);
    }
}

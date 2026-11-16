using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelCandidatePrecisionTests
{
    [Theory]
    [InlineData("FitLong", 0)]
    [InlineData("FitLong", 45)]
    [InlineData("FitMedium", 0)]
    [InlineData("RowShort", 0)]
    [InlineData("RowShort", 45)]
    [InlineData("ChainEndShort", 0)]
    [InlineData("ChainEndShort", 90)]
    [InlineData("IsolatedShort", 0)]
    public void TranslationPreservesSemanticCandidateOrder(string kind, double angle)
    {
        LayoutLabel label = Label(angle);
        var role = new LabelRole(Enum.Parse<LabelKind>(kind), kind == "ChainEndShort" ? AlongDirection.Both : AlongDirection.None);
        var expected = SemanticOrder(label, role);
        for (int i = 0; i < 200; i++)
        {
            var translation = new LabelPoint(10000.0000007 + i * 0.03125, -4567.890123 - i * 0.017);
            LayoutLabel translated = label with { Origin = label.Origin + translation, DefaultPosition = label.DefaultPosition + translation };
            Assert.Equal(expected, SemanticOrder(translated, role));
        }
    }

    [Fact]
    public void TranslationPreservesCandidateIdentityAndPreferenceComparison()
    {
        LayoutLabel label = Label(0);
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None);
        IReadOnlyList<LabelCandidate> expected = LabelCandidates.BuildCandidates(label, role);
        var translation = new LabelPoint(10000.0000007, -4567.890123);
        IReadOnlyList<LabelCandidate> actual = LabelCandidates.BuildCandidates(label with { Origin = translation, DefaultPosition = translation }, role);
        Assert.Equal(expected.Select(candidate => candidate.CandidateKey), actual.Select(candidate => candidate.CandidateKey));
        for (int i = 1; i < actual.Count; i++)
        {
            Assert.True(LabelCandidates.ComparePreference(actual[i - 1], actual[i]) <= 0);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    [InlineData(90)]
    public void OriginCancellationNoiseDoesNotReverseSymmetricSlots(double angle)
    {
        LayoutLabel label = Label(angle);
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None);
        var expected = SemanticOrder(label, role);
        for (int i = -20; i <= 20; i++)
        {
            LayoutLabel perturbed = label with { Origin = new LabelPoint(i * 1e-12, -i * 1e-12) };
            Assert.Equal(expected, SemanticOrder(perturbed, role));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    [InlineData(90)]
    public void TranslationPreservesSymmetricHerringboneOrder(double angle)
    {
        LayoutLabel label = Label(angle) with { CharCount = 3 };
        LabelCandidate anchor = LabelCandidates.CreateDefaultCandidate(label);
        int[] expected = [.. LabelCandidates.EnumerateHerringboneCandidates(label, anchor, 2).Select(candidate => Math.Sign(candidate.AlongShift))];
        for (int i = 0; i < 200; i++)
        {
            var translation = new LabelPoint(10000.0000007 + i * 0.03125, -4567.890123 - i * 0.017);
            LayoutLabel translated = label with { Origin = translation, DefaultPosition = translation };
            LabelCandidate translatedAnchor = LabelCandidates.CreateDefaultCandidate(translated);
            Assert.Equal(expected, LabelCandidates.EnumerateHerringboneCandidates(translated, translatedAnchor, 2).Select(candidate => Math.Sign(candidate.AlongShift)));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    [InlineData(90)]
    [InlineData(13)]
    [InlineData(60)]
    [InlineData(135)]
    public void TranslationPreservesLeaderShelfEndpoints(double angle)
    {
        LayoutLabel label = Label(angle);
        LabelCandidate anchor = LabelCandidates.CreateDefaultCandidate(label);
        LabelCandidate expected = LabelCandidates.CreateColumnCandidate(label, anchor, 2, 0);
        for (int i = 0; i < 200; i++)
        {
            var translation = new LabelPoint(10000.0000007 + i * 0.03125, -4567.890123 - i * 0.017);
            LayoutLabel translated = label with { Origin = translation, DefaultPosition = translation };
            LabelCandidate actual = LabelCandidates.CreateColumnCandidate(translated, LabelCandidates.CreateDefaultCandidate(translated), 2, 0);
            Assert.True((actual.Elbow - translation - expected.Elbow).Length <= 1e-9);
            Assert.True((actual.End - translation - expected.End).Length <= 1e-9);
        }
    }
    [Fact]
    public void CandidateKeyCanonicalizesNegativeZero()
    {
        LayoutLabel label = Label(0);
        LabelCandidate anchor = LabelCandidates.CreateDefaultCandidate(label);
        LabelCandidate zero = LabelCandidates.CreateColumnCandidate(label, anchor, 2, 0);
        LabelCandidate noise = LabelCandidates.CreateColumnCandidate(label, anchor, 2, -1e-12);
        Assert.Equal(zero.CandidateKey, noise.CandidateKey);
        Assert.EndsWith(":0", noise.CandidateKey, StringComparison.Ordinal);
    }

    private static (int Row, int Step, int Side, int Sign)[] SemanticOrder(LayoutLabel label, LabelRole role) =>
        [.. LabelCandidates.BuildCandidates(label, role).Select(candidate => (candidate.Row, candidate.Step, candidate.Side, Math.Sign(candidate.AlongShift)))];

    private static LayoutLabel Label(double angle)
    {
        double radians = angle * Math.PI / 180;
        var along = new LabelPoint(Math.Cos(radians), Math.Sin(radians));
        return new LayoutLabel(0, 0, 0, 1.37, new LabelPoint(0, 0), new LabelPoint(0, 0), along, along.Perp, 0.411, 0.137, ChainKey: "precision");
    }
}

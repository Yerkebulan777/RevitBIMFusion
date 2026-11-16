using System.Diagnostics;
using AutoDimensionModule.Services.TextLayout;
using Xunit;
using Xunit.Abstractions;

namespace AutoDimensionModule.Tests;

public sealed class LabelCandidateEquivalenceTests(ITestOutputHelper output)
{
    [Fact]
    public void CandidateGeometryAndPreferenceMatchSlotContract()
    {
        foreach (LayoutLabel label in Labels())
        {
            LabelRole role = Role(label.Id);
            IReadOnlyList<LabelCandidate> candidates = LabelCandidates.BuildCandidates(label, role);
            Assert.Equal(candidates.Count, candidates.Select(candidate => candidate.CandidateKey).Distinct().Count());
            var actualSlots = candidates.Select(candidate => (candidate.Row, candidate.Step, candidate.Side, Math.Sign(candidate.AlongShift))).ToArray();
            var expectedSlots = ExpectedSlots(label, role).ToArray();
            Assert.Equal(expectedSlots.Length, actualSlots.Length);
            Assert.True(expectedSlots.ToHashSet().SetEquals(actualSlots));
            for (int i = 0; i < candidates.Count; i++)
            {
                LabelCandidate candidate = candidates[i];
                int sign = Math.Sign(candidate.AlongShift);
                double along = candidate.Step == 0 ? 0 : sign * (label.Width + label.Height * (candidate.Step - 1) * 0.5);
                double defaultAlong = (label.DefaultPosition - label.Origin).Dot(label.Along);
                double endRoom = (label.Length - label.Width) / 2 - LabelLayoutConfig.CalculateFitSegmentEndGap(candidate.Step) - (sign * defaultAlong);
                if (role.IsFit && candidate.Row == 0 && !candidate.IsNeighborLine && candidate.Step > 0 && Math.Abs(along) > endRoom + 1e-9)
                {
                    along = sign * endRoom; // segment-end slide slot
                }
                double row = candidate.Row == 0 ? 0 : candidate.Side * label.Height * (1.25 + (candidate.Row - 1) * 1.5);
                LabelPoint position = label.DefaultPosition + label.Along * along + label.Normal * row;
                Assert.True((candidate.Position - position).Length <= 1e-9);
                Assert.Equal(new LabelQuad(position + label.Along.Perp * (label.Height / 2), label.Along, label.Width / 2, label.Height / 2), candidate.Frame);
                Assert.Equal(label.Origin, candidate.Origin);
                AlongDirection preferred = role.AlongPreference;
                int against = preferred is AlongDirection.Positive or AlongDirection.Negative && sign != 0
                    && (sign < 0 ? AlongDirection.Negative : AlongDirection.Positive) != preferred ? 1 : 0;
                Assert.Equal(against, candidate.AgainstPreferred);
                Assert.Equal(candidate.Row != 0 || candidate.Step != 0, candidate.HasLeader);
                Assert.Equal(along, candidate.AlongShift, 9);
                Assert.Equal(Math.Max(Math.Abs(along) / label.AlongPitch, Math.Abs(row) / label.RowPitch), candidate.DistanceFromDefault, 9);
                LabelPoint left = position - label.Along * (label.Width / 2);
                LabelPoint right = position + label.Along * (label.Width / 2);
                Assert.True((candidate.Elbow - left).Length <= 1e-9 || (candidate.Elbow - right).Length <= 1e-9);
                Assert.True((candidate.Elbow + candidate.End - position * 2).Length <= 1e-9);
                Assert.True((candidate.Elbow - label.Origin).Length <= (candidate.End - label.Origin).Length + 1e-9);
                Assert.Equal($"{label.ChainKey}:{label.Sequence}", candidate.TextKey);
                if (i > 0)
                {
                    Assert.True(LabelCandidates.ComparePreference(candidates[i - 1], candidate) <= 0);
                }
            }
        }
    }

    [Fact]
    public void FirstCandidateEnumerationReportsWorkAndAllocations()
    {
        LayoutLabel[] labels = Labels();
        foreach (LayoutLabel label in labels)
        {
            _ = LabelCandidates.EnumerateCandidates(label, Role(label.Id), null).First();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        int created = 0;
        for (int repeat = 0; repeat < 20; repeat++)
        {
            foreach (LayoutLabel label in labels)
            {
                Assert.NotNull(LabelCandidates.EnumerateCandidates(label, Role(label.Id), null).First());
                created++;
            }
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine($"first candidates={created}; ms={watch.Elapsed.TotalMilliseconds:F1}; bytes={allocated}");
        Assert.Equal(1280, created);
        Assert.True(allocated < 16_000_000, $"Allocated {allocated} bytes for {created} candidates");
    }

    private static IEnumerable<(int Row, int Step, int Side, int Sign)> ExpectedSlots(LayoutLabel label, LabelRole role)
    {
        if (role.IsFit)
        {
            yield return (0, 0, 1, 0);
            double defaultAlong = (label.DefaultPosition - label.Origin).Dot(label.Along);
            foreach (int sign in new[] { -1, 1 })
            {
                int last = 0;
                for (int step = 1; step <= LabelLayoutConfig.FitMaxAlongSteps; step++)
                {
                    double shift = sign * (label.Width + label.Height * (step - 1) * 0.5);
                    double maxFitShift = (label.Length - label.Width) / 2 - LabelLayoutConfig.CalculateFitSegmentEndGap(step);
                    if (Math.Abs(defaultAlong + shift) <= maxFitShift + 1e-9)
                    {
                        last = step;
                        yield return (0, step, 1, sign);
                    }
                }

                double nearMax = (label.Length - label.Width) / 2 - LabelLayoutConfig.CalculateFitSegmentEndGap(1);
                double room = nearMax - (sign * defaultAlong);
                if (last == 0 && room > 1e-9)
                {
                    yield return (0, 1, 1, sign);
                }
            }

            foreach ((int side, int row) in new[] { (1, 1), (-1, 1), (1, 2), (-1, 2), (1, 3), (-1, 3) })
            {
                for (int step = 1; step <= 5; step++)
                {
                    yield return (row, step, side, -1);
                    yield return (row, step, side, 1);
                }
            }
            yield break;
        }

        if (role.Kind == LabelKind.ChainEndShort)
        {
            foreach (int sign in new[] { -1, 1 })
            {
                for (int step = 1; step <= LabelLayoutConfig.ChainEndMaxAlongSteps; step++)
                {
                    yield return (0, step, 1, sign);
                }
            }

            foreach ((int side, int row) in new[] { (1, 1), (-1, 1), (1, 2), (-1, 2), (1, 3), (-1, 3) })
            {
                for (int step = 1; step <= 5; step++)
                {
                    yield return (row, step, side, -1);
                    yield return (row, step, side, 1);
                }
            }
            yield break;
        }

        if (role.LineDirections != AlongDirection.None)
        {
            for (int step = 1; step <= LabelLayoutConfig.NeighborFitAlongSteps; step++)
            {
                yield return (0, step, 1, 1);
            }
        }

        foreach ((int side, int row, int maxStep) in new[] { (1, 1, 5), (-1, 1, 5), (1, 2, 5), (1, 3, 5), (1, 4, 3), (1, 5, 3), (-1, 2, 3), (-1, 3, 3) })
        {
            for (int step = 1; step <= maxStep; step++)
            {
                yield return (row, step, side, -1);
                yield return (row, step, side, 1);
            }
        }
    }

    private static LayoutLabel[] Labels() => [.. Enumerable.Range(0, 64).Select(i =>
    {
        LabelPoint along = (i % 4) switch
        {
            0 => new(1, 0),
            1 => new(0.7071067811865476, 0.7071067811865476),
            2 => new(6.123233995736766E-17, 1),
            _ => new(-0.7071067811865475, 0.7071067811865476),
        };
        var origin = new LabelPoint(i % 7, i % 5);
        return new LayoutLabel(i, i / 8, i % 8, i % 3 == 0 ? 10 : 0.7,
            origin, origin + along * (i % 3 - 1), along, along.Perp, 3, 1,
            ChainKey: $"baseline-{i / 8}");
    })];

    private static LabelRole Role(int index) => (index % 4) switch
    {
        0 => new(LabelKind.FitLong, AlongDirection.None),
        1 => new(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive),
        2 => new(LabelKind.ChainEndShort, AlongDirection.Both, AlongDirection.Negative),
        _ => new(LabelKind.IsolatedShort, AlongDirection.None, AlongDirection.Positive) { LineDirections = AlongDirection.Positive },
    };
}

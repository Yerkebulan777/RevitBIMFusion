using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using AutoDimensionModule.Services.TextLayout;
using Xunit;
using Xunit.Abstractions;

namespace AutoDimensionModule.Tests;

public sealed class LabelCandidateEquivalenceTests(ITestOutputHelper output)
{
    [Fact]
    public void CandidateOrderAndGeometryMatchBaseline()
    {
        var candidates = Labels().Select((label, index) =>
            LabelCandidates.BuildCandidates(label, Role(index)).Select(candidate => new
            {
                Candidate = candidate,
                candidate.IsLineFallback,
                candidate.IsPrimaryLine,
                candidate.DirectionOverRoom,
            }).ToArray()).ToArray();
        string fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(candidates)));
        output.WriteLine(fingerprint);
        Assert.Equal("4E84BAB496D1797CC464282B9941E1EDE1055F03502ACC6C19B39D860BEF44B0", fingerprint);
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
            ChainKey: $"baseline-{i / 8}")
        {
            StaysInRoom = i % 2 == 0 ? static p => p.X >= -2 && p.Y <= 12 : null,
        };
    })];

    private static LabelRole Role(int index) => (index % 4) switch
    {
        0 => new(LabelKind.Fit, AlongDirection.None),
        1 => new(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive),
        2 => new(LabelKind.LineShort, AlongDirection.Both, AlongDirection.Negative),
        _ => new LabelRole(LabelKind.RowShort, AlongDirection.Positive) { GroupEdge = true },
    };
}

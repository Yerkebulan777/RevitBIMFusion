using System.Diagnostics;
using AutoDimensionModule.Services.TextLayout;
using Xunit;
using Xunit.Abstractions;

namespace AutoDimensionModule.Tests;

// Микробенчмарк плотной раскладки: показывает распределение времени по секциям
// (LabelBatchLayout.LastTiming) и проверяет повторяемость результата.
public sealed class LabelBatchLayoutBenchmarkTests(ITestOutputHelper output)
{
    [Fact]
    public void RepeatedLayoutsReuseCandidatePoolsWithoutChangingPlacements()
    {
        (LayoutLabel[] labels, IReadOnlyList<LabelQuad>[] obstacles) = BuildDensePlan(chains: 40, perChain: 14);
        var cache = new LabelBatchLayout.CandidateCache();
        _ = LabelBatchLayout.ArrangeLabels(labels, obstacles, cache: cache);
        var watch = Stopwatch.StartNew();
        LabelLayoutResult cached = LabelBatchLayout.ArrangeLabels(labels, obstacles, cache: cache);
        double cachedMs = watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        LabelLayoutResult fresh = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        output.WriteLine($"candidate cache: {cachedMs:0} ms; fresh: {watch.Elapsed.TotalMilliseconds:0} ms");
        Assert.Equal(fresh.UnresolvedCount, cached.UnresolvedCount);
        Assert.Equal(fresh.Placements, cached.Placements);
        Assert.Equal(fresh.CandidateCount, cached.CandidateCount);
    }

    [Fact]
    public void DensePlanLayoutIsDeterministicAndReportsSectionCost()
    {
        (LayoutLabel[] labels, IReadOnlyList<LabelQuad>[] obstacles) = BuildDensePlan(chains: 40, perChain: 14);
        _ = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        _ = LabelBatchLayout.TakeTotals();
        LabelLayoutResult? first = null;
        double[] times = new double[2];
        for (int run = 0; run < times.Length; run++)
        {
            var watch = Stopwatch.StartNew();
            LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles);
            times[run] = watch.Elapsed.TotalMilliseconds;
            output.WriteLine($"run {run}: {times[run]:0} ms; {LabelBatchLayout.LastTiming}; unresolved {result.UnresolvedCount}");
            output.WriteLine($"obstacle {LabelBatchLayout.ObstacleTicks * 1000.0 / Stopwatch.Frequency:0} ms / {LabelBatchLayout.ObstacleCalls} calls; " +
                $"blocker {LabelBatchLayout.BlockerTicks * 1000.0 / Stopwatch.Frequency:0} ms / {LabelBatchLayout.BlockerCalls} calls; " +
                $"materialize {LabelBatchLayout.MaterializeTicks * 1000.0 / Stopwatch.Frequency:0} ms / {LabelBatchLayout.MaterializeCalls} calls");
            LabelBatchLayout.ObstacleTicks = LabelBatchLayout.BlockerTicks = LabelBatchLayout.MaterializeTicks = 0;
            LabelBatchLayout.ObstacleCalls = LabelBatchLayout.BlockerCalls = LabelBatchLayout.MaterializeCalls = 0;
            if (first is null)
            {
                first = result;
                continue;
            }

            Assert.Equal(LabelLayoutTestKit.Keys(first), LabelLayoutTestKit.Keys(result));
        }

        output.WriteLine($"labels {labels.Length}, min {times.Min():0} ms");
    }

    private static (LayoutLabel[] Labels, IReadOnlyList<LabelQuad>[] Obstacles) BuildDensePlan(int chains, int perChain)
    {
        const double height = 0.1, width = 0.35, pitch = 0.9, chainStep = 0.5;
        var rng = new Random(7);
        var shared = new List<LabelQuad>[4];
        for (int k = 0; k < shared.Length; k++)
        {
            shared[k] = [];
            for (int w = 0; w < 60; w++)
            {
                double x = 1 + (rng.NextDouble() * perChain * pitch);
                double y = 1 + (rng.NextDouble() * chains * chainStep);
                shared[k].Add(new LabelQuad(new LabelPoint(x, y), new LabelPoint(0.94, 0.34), 0.25, 0.06));
            }
        }

        var labels = new List<LayoutLabel>(chains * perChain);
        int id = 0;
        for (int i = 0; i < chains; i++)
        {
            double y = 1 + (i * chainStep);
            string key = "b" + i;
            for (int j = 0; j < perChain; j++)
            {
                double x = 0.5 + (j * pitch) + (0.07 * (i % 5));
                labels.Add(new LayoutLabel(id, i, j, perChain * pitch, new LabelPoint(x, y), new LabelPoint(x, y),
                    new LabelPoint(1, 0), new LabelPoint(0, 1), width, height, ChainKey: key, CharCount: 4));
                id++;
            }
        }

        IReadOnlyList<LabelQuad>[] perLabel = [.. labels.Select((_, i) => (IReadOnlyList<LabelQuad>)shared[i % shared.Length])];
        return ([.. labels], perLabel);
    }
}

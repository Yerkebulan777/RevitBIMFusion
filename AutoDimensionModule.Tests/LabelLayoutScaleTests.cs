using System.Diagnostics;
using AutoDimensionModule.Services.TextLayout;
using Xunit;
using Xunit.Abstractions;

namespace AutoDimensionModule.Tests;

public sealed class LabelLayoutScaleTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(20)]
    [InlineData(100)]
    [InlineData(300)]
    [InlineData(500)]
    public void GreedyLayoutScalesWithObstacles(int labelCount)
    {
        var labels = new LayoutLabel[labelCount];
        var obstacles = new IReadOnlyList<LabelBox>[labelCount];
        var wall = new LabelBox(-40, -2, 40, 2);
        for (int i = 0; i < labelCount; i++)
        {
            double x = i * 4;
            labels[i] = new LayoutLabel(i, 0, i, i % 5 == 0 ? 10 : 0.7, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "scale");
            obstacles[i] = [wall, new LabelBox(x - 0.4, 3, x + 0.4, 8)];
        }

        var watch = Stopwatch.StartNew();
        LabelLayoutResult result = LabelBatchLayout.Run(labels, obstacles, TimeSpan.FromSeconds(30));
        watch.Stop();

        output.WriteLine(
            $"labels={labelCount} elapsed={watch.Elapsed.TotalMilliseconds:F1}ms unresolved={result.UnresolvedCount} candidates={result.CandidateCount} obstacleChecks={result.ObstacleChecks}");

        Assert.Equal(labelCount, result.Placements.Length);
        Assert.True(result.UnresolvedCount < labelCount);
    }
}

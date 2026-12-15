using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelObstacleSourceTests
{
    [Fact]
    public void ReportsOnlyIntersectingSourcesAndDeduplicatesWallSections()
    {
        LabelQuad frame = LabelQuad.FromBox(new XyBox(0, 0, 2, 2));
        LabelObstacle[] obstacles =
        [
            new(LabelQuad.FromBox(new XyBox(10, 10, 11, 11)), "колонна ElementId=10"),
            new(LabelQuad.FromBox(new XyBox(1, 1, 3, 3)), "стена ElementId=20"),
            new(LabelQuad.FromBox(new XyBox(0.5, 0.5, 1, 1)), "стена ElementId=20"),
            new(LabelQuad.FromBox(new XyBox(0, 0, 1, 1)), "сохранённый текст размера ElementId=30"),
        ];

        Assert.Equal("стена ElementId=20 / сохранённый текст размера ElementId=30", LabelTrace.DescribeObstacles(frame, obstacles));
    }

    [Fact]
    public void CacheKeepsFrameAndSourceTogetherAndSnapshotsInput()
    {
        LabelQuad first = LabelQuad.FromBox(new XyBox(0, 0, 2, 2));
        LabelQuad second = LabelQuad.FromBox(new XyBox(10, 10, 11, 11));
        List<LabelObstacle> collected = [new(first, "стена ElementId=20"), new(second, "колонна ElementId=10")];

        var obstacles = new LabelObstacles(collected);
        collected.Clear();

        Assert.Equal([first, second], obstacles.Frames);
        Assert.Same(obstacles.Frames, obstacles.Frames);
        Assert.Equal(2, obstacles.Entries.Count);
        Assert.Equal("стена ElementId=20", LabelTrace.DescribeObstacles(first, obstacles.Entries));
        Assert.Equal("колонна ElementId=10", LabelTrace.DescribeObstacles(second, obstacles.Entries));
    }

    [Fact]
    public void EmptyObstaclesHaveNoFramesOrDiagnosticSources()
    {
        var obstacles = new LabelObstacles([]);

        Assert.Empty(obstacles.Frames);
        Assert.Empty(obstacles.Entries);
        Assert.Equal(string.Empty, LabelTrace.DescribeObstacles(default, obstacles.Entries));
    }

    [Fact]
    public void ReportsIntersectingExistingDimensionLineObstacle()
    {
        LabelQuad frame = LabelQuad.FromBox(new XyBox(0, 0, 2, 2));
        LabelObstacle[] obstacles =
        [
            new(LabelQuad.FromBox(new XyBox(0, 0, 1, 1)), "сохранённая размерная линия"),
        ];

        Assert.Equal("сохранённая размерная линия", LabelTrace.DescribeObstacles(frame, obstacles));
    }
}

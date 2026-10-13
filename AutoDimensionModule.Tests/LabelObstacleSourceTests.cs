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
        LabelQuad[] obstacles =
        [
            LabelQuad.FromBox(new XyBox(10, 10, 11, 11)),
            LabelQuad.FromBox(new XyBox(1, 1, 3, 3)),
            LabelQuad.FromBox(new XyBox(0.5, 0.5, 1, 1)),
            LabelQuad.FromBox(new XyBox(0, 0, 1, 1)),
        ];
        string[] sources = ["колонна ElementId=10", "стена ElementId=20", "стена ElementId=20", "сохранённый текст размера ElementId=30"];

        Assert.Equal("стена ElementId=20 / сохранённый текст размера ElementId=30", LabelTrace.DescribeObstacles(frame, obstacles, sources));
    }
}

using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class InvisibleBoundLogTests
{
    [Fact]
    public void SummarizeEmptyIsEmpty()
    {
        Assert.Equal(string.Empty, InvisibleBoundLog.Summarize([]));
    }

    [Fact]
    public void SummarizeNoIdCountsSegmentsWithoutIds()
    {
        InvisibleBoundLog.Hit[] hits =
        [
            new(-1, "no-id", 0, null),
            new(-1, "no-id", 0, null),
            new(-1, "no-id", 0, null),
        ];

        Assert.Equal("no-id 3", InvisibleBoundLog.Summarize(hits));
    }

    [Fact]
    public void SummarizeHiddenDedupsIdsAndKeepsWidthGroup()
    {
        InvisibleBoundLog.Hit[] hits =
        [
            new(5219561, "hidden:view", 20, "Отделка"),
            new(5219561, "hidden:view", 20, "Отделка"),
            new(5811318, "hidden:view", 20, "Отделка"),
            new(5638449, "sep", 0, null),
        ];

        Assert.Equal(
            "sep 1: 5638449; hidden:view 2 20mm Отделка: 5219561, 5811318",
            InvisibleBoundLog.Summarize(hits));
    }

    [Fact]
    public void SummarizeWidthRangeAndSeveralGroups()
    {
        InvisibleBoundLog.Hit[] hits =
        [
            new(1, "hidden:view", 15, "Отделка"),
            new(2, "hidden:view", 25, "Перегородки"),
        ];

        Assert.Equal(
            "hidden:view 2 15-25mm Отделка/Перегородки: 1, 2",
            InvisibleBoundLog.Summarize(hits));
    }
}

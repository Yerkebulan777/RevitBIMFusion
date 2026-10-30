using AutoDimensionModule.Ui;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionCopyFilterTests
{
    [Theory]
    [InlineData("План 2", "АР", null, "", false)]
    [InlineData("План 2", "АР", "АР", "  ПЛАН  ", true)]
    [InlineData("План 2", "АР", "КР", "план", false)]
    [InlineData("План 2", "АР", "АР", "этаж", false)]
    public void CombinesTypeAndName(string name, string type, string? selectedType, string query, bool expected)
    {
        Assert.Equal(expected, DimensionCopyFilter.Matches(name, type, selectedType, query));
    }
}
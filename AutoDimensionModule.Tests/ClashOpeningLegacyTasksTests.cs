using ClashWorksModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class ClashOpeningLegacyTasksTests
{
    [Theory]
    [InlineData(ClashOpeningLegacyTasks.WallRectangular, true)]
    [InlineData(ClashOpeningLegacyTasks.WallRound, true)]
    [InlineData(ClashOpeningLegacyTasks.SlabRectangular, true)]
    [InlineData(ClashOpeningLegacyTasks.SlabRound, true)]
    public void LegacyFamilyNamesAreRecognized(string familyName, bool expected)
    {
        Assert.Equal(expected, ClashOpeningLegacyTasks.IsLegacyFamilyName(familyName));
    }

    [Theory]
    [InlineData("Задание на отверстие")]
    [InlineData("Пересечение_Стена")]
    [InlineData("")]
    public void CurrentAndUnknownFamiliesAreNotLegacy(string familyName)
    {
        Assert.False(ClashOpeningLegacyTasks.IsLegacyFamilyName(familyName));
    }
}

using ClashWorksModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class ClashListPlacementTests
{
    [Theory]
    [InlineData("Корпус_АР", false)]
    [InlineData("Корпус-КЖ.2", false)]
    [InlineData("Корпус_KZh", false)]
    [InlineData("Корпус_ов", true)]
    [InlineData("Корпус_ВК2", true)]
    [InlineData("Building-VK", true)]
    [InlineData("Кровля", null)]
    [InlineData("Корпус_АР_ОВ", null)]
    [InlineData("Корпус_ОВ_ВК", null)]
    [InlineData("Корпус_АР_КЖ", null)]
    [InlineData("Корпус_ОВ_OV", true)]
    public void DetectsAnUnambiguousSectionInTheModelName(string title, bool? bySystem) =>
        Assert.Equal(bySystem, ClashListPlacement.GroupBySystem(title));

    [Fact]
    public void ArchitecturalAndStructuralGroupsDistinguishElementsWithTheSameName()
    {
        Assert.Equal("Стена · ID 17", ClashListPlacement.GroupLabel(false, "С1", "Стена", 17));
        Assert.Equal("Стена · ID 42", ClashListPlacement.GroupLabel(false, "С1", "Стена", 42));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public void SystemGroupsCombineElementsWithDifferentIds(bool? bySystem)
    {
        Assert.Equal("Система: В1", ClashListPlacement.GroupLabel(bySystem, " В1 ", "Труба", 17));
        Assert.Equal("Система: В1", ClashListPlacement.GroupLabel(bySystem, "В1", "Отвод", 42));
    }

    [Fact]
    public void UsesSectionWhenSystemNameIsMissing()
    {
        Assert.Equal("Без системы", ClashListPlacement.GroupLabel(true, " ", "Труба", 17));
        Assert.Equal("Труба · ID 17", ClashListPlacement.GroupLabel(null, null, "Труба", 17));
    }

    [Fact]
    public void KeepsIssueHashStableDuringReview()
    {
        var issue = new ClashIssue("Конфликт 1", "", ClashStatus.New, "", null, null, null);
        int originalHash = issue.GetHashCode();

        issue.ListPlacement = new ClashListPlacement(new ClashListLevel("Этаж 1", 0), "Система: В1");
        issue.MarkedResolved = true;
        issue.IsLinkMissing = true;

        Assert.Equal(originalHash, issue.GetHashCode());
    }

}

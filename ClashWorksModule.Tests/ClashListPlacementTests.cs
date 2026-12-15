using ClashWorksModule.Core;
using Xunit;

namespace ClashWorksModule.Tests;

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

    [Fact]
    public void AssignGroupLevelsUsesLowestVisibleLevelPerGroup()
    {
        var floor1 = new ClashListLevel("Этаж 1", 0);
        var floor2 = new ClashListLevel("Этаж 2", 10);
        var floor3 = new ClashListLevel("Этаж 3", 20);
        var upper = new ClashIssue("Конфликт 1", "", ClashStatus.New, "", null, null, null)
        {
            ListPlacement = new ClashListPlacement(floor3, "Система: В1"),
        };
        var lower = new ClashIssue("Конфликт 2", "", ClashStatus.New, "", null, null, null)
        {
            ListPlacement = new ClashListPlacement(floor1, "система: в1"),
        };
        var other = new ClashIssue("Конфликт 3", "", ClashStatus.New, "", null, null, null)
        {
            ListPlacement = new ClashListPlacement(floor2, "Система: П1"),
        };

        ClashListPlacement.AssignGroupLevels([upper, lower, other], _ => true);

        Assert.Equal(floor1, upper.ListPlacement.GroupLevel);
        Assert.Equal(floor3, upper.ListPlacement.Level);
        Assert.Equal(floor1, lower.ListPlacement.GroupLevel);
        Assert.Equal(floor2, other.ListPlacement.GroupLevel);
    }

    [Fact]
    public void AssignGroupLevelsIgnoresFilteredOutIssues()
    {
        var floor1 = new ClashListLevel("Этаж 1", 0);
        var floor3 = new ClashListLevel("Этаж 3", 20);
        var hiddenResolved = new ClashIssue("Конфликт 1", "", ClashStatus.Resolved, "", null, null, null)
        {
            ListPlacement = new ClashListPlacement(floor1, "Система: В1"),
        };
        var visibleActive = new ClashIssue("Конфликт 2", "", ClashStatus.Active, "", null, null, null)
        {
            ListPlacement = new ClashListPlacement(floor3, "Система: В1"),
        };

        ClashListPlacement.AssignGroupLevels([hiddenResolved, visibleActive], issue => issue.Status != ClashStatus.Resolved);

        Assert.Equal(floor3, visibleActive.ListPlacement.GroupLevel);
        Assert.Equal(floor1, hiddenResolved.ListPlacement.GroupLevel);
    }

    [Fact]
    public void LevelComparisonOrdersByElevationThenLabelWithUnassignedLast()
    {
        var basement = new ClashListLevel("Подвал", -3);
        var floor1A = new ClashListLevel("Этаж 1А", 0);
        var floor1B = new ClashListLevel("Этаж 1Б", 0);
        ClashListLevel[] ordered = [ClashListLevel.Unassigned, floor1B, basement, floor1A];

        Array.Sort(ordered, ClashListLevel.Compare);

        Assert.Equal([basement, floor1A, floor1B, ClashListLevel.Unassigned], ordered);
    }

    [Fact]
    public void DefaultIssuePlacementIsPendingWithEmptyLevelLabel()
    {
        var issue = new ClashIssue("Конфликт 1", "", ClashStatus.New, "", null, null, null);

        Assert.Equal(ClashListPlacement.Pending, issue.ListPlacement);
        Assert.Equal("", issue.ListPlacement.Level.Label);
    }

    [Fact]
    public void AssignGroupLevelsHandlesAllFilteredOutIssues()
    {
        var floor1 = new ClashListLevel("Этаж 1", 0);
        var issue = new ClashIssue("Конфликт 1", "", ClashStatus.Resolved, "", null, null, null)
        {
            ListPlacement = new ClashListPlacement(floor1, "Система: В1"),
        };

        ClashListPlacement.AssignGroupLevels([issue], _ => false);

        Assert.Equal(floor1, issue.ListPlacement.GroupLevel);
    }

    [Fact]
    public void AssignGroupLevelsPrefersAssignedLevelOverUnassignedInSameGroup()
    {
        var floor2 = new ClashListLevel("Этаж 2", 10);
        var unassigned = new ClashIssue("Конфликт 1", "", ClashStatus.Active, "", null, null, null)
        {
            ListPlacement = new ClashListPlacement(ClashListLevel.Unassigned, "Система: В1"),
        };
        var assigned = new ClashIssue("Конфликт 2", "", ClashStatus.Active, "", null, null, null)
        {
            ListPlacement = new ClashListPlacement(floor2, "Система: В1"),
        };

        ClashListPlacement.AssignGroupLevels([unassigned, assigned], _ => true);

        Assert.True(ClashListLevel.Unassigned.IsUnassigned);
        Assert.True(ClashListPlacement.Pending.Level.IsUnassigned);
        Assert.False(floor2.IsUnassigned);
        Assert.Equal(floor2, unassigned.ListPlacement.GroupLevel);
        Assert.Equal(floor2, assigned.ListPlacement.GroupLevel);
    }

    [Fact]
    public void AssignGroupLevelsIgnoresMergedInnerRows()
    {
        var floor1 = new ClashListLevel("Этаж 1", 0);
        var floor3 = new ClashListLevel("Этаж 3", 20);
        var duct = new ClashIssue("Конфликт 1", "", ClashStatus.Active, "",
            new ClashElement(10, "AR.rvt"), new ClashElement(20, "OV.rvt"), null, RowFingerprint: "duct")
        {
            ListPlacement = new ClashListPlacement(floor1, "Система: В1"),
        };
        var insulation = new ClashIssue("Конфликт 2", "", ClashStatus.Active, "",
            new ClashElement(10, "AR.rvt"), new ClashElement(21, "OV.rvt"), null, RowFingerprint: "insulation")
        {
            ListPlacement = new ClashListPlacement(floor3, "Система: В1"),
        };
        ClashIssue.MergeLayers([duct, insulation], element => element.Id == 21 ? (20L, ClashLayer.Insulation) : null);

        ClashListPlacement.AssignGroupLevels([duct, insulation], issue => !issue.IsInner);

        Assert.True(duct.IsInner);
        Assert.Equal(floor3, insulation.ListPlacement.GroupLevel);
    }
}

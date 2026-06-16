using RevitUtils.Models;
using Xunit;

namespace RevitUtils.Tests.Helpers;

public class SheetModelHelperTests
{
    [Fact]
    public void SortByBrowserOrder_keeps_sheets_without_browser_group()
    {
        TestSheet ungrouped = CreateSheet("A-001", [], 0);
        TestSheet grouped = CreateSheet("A-002", ["Architecture"], 1);

        List<TestSheet> sorted = Sort([grouped, ungrouped]);

        Assert.Contains(ungrouped, sorted);
        Assert.Contains(grouped, sorted);
    }

    [Fact]
    public void SortByBrowserOrder_uses_full_sheet_number_text_instead_of_numeric_value()
    {
        TestSheet a2 = CreateSheet("A-2", ["Architecture"], 0);
        TestSheet a10 = CreateSheet("A-10", ["Architecture"], 1);

        List<TestSheet> sorted = Sort([a2, a10]);

        Assert.Equal(["A-10", "A-2"], sorted.Select(sheet => sheet.SheetNumber));
    }

    [Fact]
    public void SortByBrowserOrder_sorts_by_browser_folder_path_before_sheet_number()
    {
        TestSheet secondDiscipline = CreateSheet("A-001", ["02", "Architecture"], 0);
        TestSheet firstDiscipline = CreateSheet("S-001", ["01", "Structure"], 1);

        List<TestSheet> sorted = Sort([secondDiscipline, firstDiscipline]);

        Assert.Equal(["S-001", "A-001"], sorted.Select(sheet => sheet.SheetNumber));
    }

    [Fact]
    public void SortByBrowserOrder_applies_descending_browser_leaf_order()
    {
        TestSheet lower = CreateSheet("A-001", ["Architecture"], 0);
        TestSheet higher = CreateSheet("A-010", ["Architecture"], 1);

        List<TestSheet> sorted = Sort([lower, higher], descending: true);

        Assert.Equal(["A-010", "A-001"], sorted.Select(sheet => sheet.SheetNumber));
    }

    private static List<TestSheet> Sort(IEnumerable<TestSheet> sheets, bool descending = false)
    {
        return SheetBrowserSorter.SortByBrowserOrder(sheets, sheet => sheet.SortKey, descending);
    }

    private static TestSheet CreateSheet(string sheetNumber, IEnumerable<string> folderPath, int fallbackOrder)
    {
        return new TestSheet(sheetNumber, SheetBrowserSortKey.FromText(folderPath, sheetNumber, fallbackOrder));
    }

    private sealed record TestSheet(string SheetNumber, SheetBrowserSortKey SortKey);
}
